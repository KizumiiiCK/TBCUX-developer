using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 统一的角色目标管理器 - 使用基于x轴位置的帧判定替代碰撞箱系统
/// </summary>
public class CharacterTargetManager : MonoBehaviour
{

    private static CharacterTargetManager _instance;
    /// <summary>
    /// 只读访问已存在的实例，不会像 <see cref="Instance"/> 那样顺手创建一个出来。
    /// 非战斗场景（主菜单等）里的调用方请用它，否则会留下一个 DontDestroyOnLoad 的空管理器。
    /// </summary>
    public static CharacterTargetManager Existing => _instance;
    public static CharacterTargetManager Instance
    {
        get
        {
            if (_instance == null)
            {
                GameObject go = new GameObject("[CharacterTargetManager]");
                _instance = go.AddComponent<CharacterTargetManager>();
                DontDestroyOnLoad(go);
            }
            return _instance;
        }
    }

    // 角色列表（按x轴位置排序，不包含基地塔）
    private List<Character> allCats = new List<Character>();
    private List<Character> allEnemies = new List<Character>();
    
    // 基地塔列表（单独注册，不参与主动检索Targets）
    private CatBase catTower;
    private DogeBase dogeTower;

    // 投射物列表（按x轴位置排序）
    // 投射物不存在Friendly攻击
    private List<Character> catProjectiles = new List<Character>();
    private List<Character> enemyProjectiles = new List<Character>();
    // 波动/烈波对象池（用于快速定位特定投射物）
    private List<WaveUnit> catWaves = new List<WaveUnit>();
    private List<WaveUnit> enemyWaves = new List<WaveUnit>();
    private List<SurgeUnit> catSurges = new List<SurgeUnit>();
    private List<SurgeUnit> enemySurges = new List<SurgeUnit>();
    
    // 攻击范围存储：角色 -> (nearRange, farRange)
    private Dictionary<Character, Vector2> attackRanges = new Dictionary<Character, Vector2>();
    
    // Friendly攻击模式存储：角色 -> 是否在Friendly模式（攻击同阵营）
    private Dictionary<Character, bool> friendlyModes = new Dictionary<Character, bool>();

    // 不可被检测角色（例如遁地潜行中的僵尸）
    private HashSet<Character> undetectableCharacters = new HashSet<Character>();
    // 拥有死亡标记的角色
    private HashSet<Character> deathMarkedCharacters = new HashSet<Character>();
    
    // 缓存：避免每帧重新分配
    private List<Character> tempTargets = new List<Character>();
    private readonly List<GameObject> tempTargetGameObjects = new List<GameObject>(16);
    // Emotion System
    private const string EmotionPrefabPath = "Effects/emotions/Emoji";
    private const string EmotionSpriteRoot = "Effects/emotions/";
    private const float EmotionLifeSeconds = 2f;
    private const float AttackEmotionImmediateChance = 0.1f;
    private const float KbEmotionImmediateChance = 0.20f;
    private const float TeamTickMinSeconds = 0.2f;
    private const float TeamTickMaxSeconds = 0.6f;
    private const float EmotionCooldownMinSeconds = 4f;
    private const float EmotionCooldownMaxSeconds = 11f;
    private const float EmotionLateBattleRampSeconds = 200f;
    // 表情播放失败时的重试间隔：保证冷却闸门在资源缺失时依然拦住全场压力统计。
    private const float EmotionSpawnFailRetrySeconds = 1f;

    /// <summary>
    /// 表情在 "UI" 排序层上占的 order 窗口（1~10，每个表情占 2 格、五个一轮）。
    /// 必须回绕不能无限递增：同层还住着状态条（StatusBar.prefab，已移到 11~20 波段），
    /// 涨上去就会永久盖住它。同时存活的表情远少于 5 个（每角色 4~11 秒冷却），
    /// 回绕时旧表情早已回收，实际不会撞。
    /// </summary>
    private const int EmojiSortingWindow = 10;
    private int emojiSortingCursor;

    private readonly Dictionary<Character, EmotionRuntimeState> emotionStates = new Dictionary<Character, EmotionRuntimeState>(256);
    private readonly Queue<EmotionEmoji> emojiPool = new Queue<EmotionEmoji>(16);
    private Sprite[][] emotionSpritesByState;
    private GameObject emojiPrefab;
    private bool emojiPrefabWarned;
    private TeamEmotionTickContext catEmotionTick = new TeamEmotionTickContext();
    private TeamEmotionTickContext enemyEmotionTick = new TeamEmotionTickContext();
    private float cumulativeCatSpawnPower;
    private float cumulativeEnemySpawnPower;
    private float battleStartTime;
    // 全场压力按帧缓存：同一帧常有多个单位同时进入攻击态，共享一份没有语义损失。
    private BattlefieldEmotionPressure catPressureCache;
    private BattlefieldEmotionPressure enemyPressureCache;
    private int catPressureFrame = -1;
    private int enemyPressureFrame = -1;

    private int updateFrameInterval = 2; // 每N帧更新一次
    private int frameCounter = 0;

    private void Awake()
    {
        if (_instance == null)
        {
            _instance = this;
            DontDestroyOnLoad(gameObject);
            battleStartTime = Time.time;
        }
        else if (_instance != this)
        {
            Destroy(gameObject);
        }
    }

    /// <summary>
    /// 注册角色到管理器
    /// </summary>
    public void RegisterCharacter(Character character)
    {
        if (character == null) return;

        if (character is CatBase catBase)
        {
            catTower = catBase;
            return;
        }
        if (character is DogeBase dogeBase)
        {
            dogeTower = dogeBase;
            return;
        }
        
        if (character.IsCat())
        {
            if (!allCats.Contains(character))
            {
                allCats.Add(character);
                cumulativeCatSpawnPower += Mathf.Max(1f, character.Health);
            }
        }
        else
        {
            if (!allEnemies.Contains(character))
            {
                allEnemies.Add(character);
                cumulativeEnemySpawnPower += Mathf.Max(1f, character.Health);
            }
        }
        
        // 初始化Friendly模式为false（默认攻击敌对阵营）
        if (!friendlyModes.ContainsKey(character))
            friendlyModes[character] = false;

        EnsureEmotionState(character);
    }

    /// <summary>
    /// 从管理器注销角色
    /// </summary>
    public void UnregisterCharacter(Character character)
    {
        if (character == null) return;

        if (character is CatBase)
        {
            if (catTower == character) catTower = null;
            return;
        }
        if (character is DogeBase)
        {
            if (dogeTower == character) dogeTower = null;
            return;
        }
        
        if (character.IsCat())
            allCats.Remove(character);
        else
            allEnemies.Remove(character);
        
        // 清理攻击范围数据和Friendly模式
        attackRanges.Remove(character);
        friendlyModes.Remove(character);
        undetectableCharacters.Remove(character);
        deathMarkedCharacters.Remove(character);
        emotionStates.Remove(character);
        RecycleEmojisOn(character);
    }

    /// <summary>
    /// 注册投射物到管理器（不参与Friendly逻辑）
    /// </summary>
    public void RegisterProjectile(Character projectile)
    {
        if (projectile == null) return;

        if (projectile.IsCat())
        {
            if (!catProjectiles.Contains(projectile))
                catProjectiles.Add(projectile);
            if (projectile is WaveUnit catWave && !catWaves.Contains(catWave))
                catWaves.Add(catWave);
            if (projectile is SurgeUnit catSurge && !catSurges.Contains(catSurge))
                catSurges.Add(catSurge);
        }
        else
        {
            if (!enemyProjectiles.Contains(projectile))
                enemyProjectiles.Add(projectile);
            if (projectile is WaveUnit enemyWave && !enemyWaves.Contains(enemyWave))
                enemyWaves.Add(enemyWave);
            if (projectile is SurgeUnit enemySurge && !enemySurges.Contains(enemySurge))
                enemySurges.Add(enemySurge);
        }
    }

    /// <summary>
    /// 从管理器注销投射物
    /// </summary>
    public void UnregisterProjectile(Character projectile)
    {
        if (projectile == null) return;

        if (projectile.IsCat())
        {
            catProjectiles.Remove(projectile);
            if (projectile is WaveUnit catWave) catWaves.Remove(catWave);
            if (projectile is SurgeUnit catSurge) catSurges.Remove(catSurge);
        }
        else
        {
            enemyProjectiles.Remove(projectile);
            if (projectile is WaveUnit enemyWave) enemyWaves.Remove(enemyWave);
            if (projectile is SurgeUnit enemySurge) enemySurges.Remove(enemySurge);
        }

        // 清理攻击范围数据（投射物不使用Friendly）
        attackRanges.Remove(projectile);
        undetectableCharacters.Remove(projectile);
        deathMarkedCharacters.Remove(projectile);
    }
    
    /// <summary>
    /// 设置角色的攻击范围
    /// 注意：策划填写的范围是正数，但猫是左向的，实际范围是 (-far, -near) + position
    /// 这里直接根据IsCat计算并存储最终用于判定的相对范围
    ///
    /// 范围变了等于「目标集合的定义」变了，所以写完立刻为该角色重搜一次，不等下一次整表 tick：
    /// 整表 tick 每 updateFrameInterval 帧才跑一轮，而攻击段推进后 Attack() 可能在下一轮之前就结算，
    /// 靠 tick 补货会留下一段目标不同步的窗口。攻击流程里 Friendly 模式切换总是紧跟一次
    /// SetAttackRange，所以这里同时也是模式变更的同步点（见 Character.Supporter_Target_Switch）。
    /// </summary>
    public void SetCharacterAttackRange(Character character, float nearRange, float farRange)
    {
        if (!WriteAttackRange(character, nearRange, farRange)) return;
        RefreshTargetsForCharacter(character);
    }

    /// <summary>
    /// 只写范围，不触发重搜。供本类内部在重搜途中补默认范围时使用，
    /// 避免绕回 UpdateTargetsForCharacter 造成递归和 tempTargets 复用冲突。
    /// </summary>
    private bool WriteAttackRange(Character character, float nearRange, float farRange)
    {
        if (character == null) return false;

        float min = Mathf.Min(nearRange, farRange)/100f;
        float max = Mathf.Max(nearRange, farRange)/100f;

        // 猫左向：范围 (-far, -near)，敌人右向：范围 (near, far)
        attackRanges[character] = character.IsCat()
            ? new Vector2(-max, -min)
            : new Vector2(min, max);
        return true;
    }
    
    /// <summary>
    /// 设置角色的Friendly攻击模式（攻击同阵营）
    /// </summary>
    public void SetCharacterFriendlyMode(Character character, bool friendly)
    {
        if (character == null) return;
        friendlyModes[character] = friendly;
    }

    public void SetCharacterUndetectable(Character character, bool undetectable)
    {
        if (character == null) return;
        character.SetUndetectableByTargeting(undetectable);
        if (undetectable) undetectableCharacters.Add(character);
        else undetectableCharacters.Remove(character);
    }

    public bool IsCharacterUndetectable(Character character)
    {
        if (character == null) return false;
        return character.IsUndetectableByTargeting() || undetectableCharacters.Contains(character);
    }

    public List<Character> GetUndetectableUnits()
    {
        List<Character> result = new List<Character>();
        foreach (var character in undetectableCharacters)
        {
            if (character == null) continue;
            if (!character.gameObject.activeInHierarchy) continue;
            result.Add(character);
        }
        return result;
    }

    public void RegisterDeathMarkedCharacter(Character character)
    {
        if (character == null) return;
        deathMarkedCharacters.Add(character);
    }

    public void UnregisterDeathMarkedCharacter(Character character)
    {
        if (character == null) return;
        deathMarkedCharacters.Remove(character);
    }

    public List<Character> GetDeathMarkedCharacters()
    {
        List<Character> result = new List<Character>();
        foreach (Character character in deathMarkedCharacters)
        {
            if (character == null) continue;
            if (!character.gameObject.activeInHierarchy) continue;
            result.Add(character);
        }
        return result;
    }

    public int FillDeathMarkedCharacters(List<Character> buffer, Character exclude = null)
    {
        if (buffer == null) return 0;
        buffer.Clear();
        foreach (Character character in deathMarkedCharacters)
        {
            if (character == null) continue;
            if (character == exclude) continue;
            if (!character.gameObject.activeInHierarchy) continue;
            buffer.Add(character);
        }
        return buffer.Count;
    }

    /// <summary>
    /// 将指定阵营的角色写入buffer（可选包含不可检测角色），用于基地倒塌等批量处理。
    /// 仅返回激活中的普通角色（不含基地塔），并自动去重。
    /// </summary>
    public int FillTeamCharacters(bool catTeam, List<Character> buffer, Character exclude = null, bool includeUndetectable = true)
    {
        if (buffer == null) return 0;
        buffer.Clear();

        List<Character> source = catTeam ? allCats : allEnemies;
        for (int i = 0; i < source.Count; i++)
        {
            Character character = source[i];
            if (!IsValidTeamMember(character, catTeam, exclude)) continue;
            buffer.Add(character);
        }

        if (includeUndetectable)
        {
            foreach (Character character in undetectableCharacters)
            {
                if (!IsValidTeamMember(character, catTeam, exclude)) continue;
                if (!buffer.Contains(character)) buffer.Add(character);
            }
        }

        return buffer.Count;
    }

    /// <summary>
    /// 以 center 为圆心、对称±radius（世界单位）填充指定阵营的角色，给光环类能力用。
    /// 和 GetTargetsInRange 不同：那个按 IsCat 做方向翻转、默认取敌对阵营，是攻击语义；
    /// 光环是对称的，且阵营由调用方（AuraPassive）根据 owner.IsCat() 现场解析。
    /// 不含基地塔（和 FillTeamCharacters 一致）。buffer 不清空，由调用方自己管，以便双阵营追加。
    /// </summary>
    public int AppendCharactersInRange(Character center, float radius, bool catTeam, List<Character> buffer,
                                      Character exclude = null, bool includeUndetectable = true)
    {
        if (buffer == null || center == null || radius <= 0f) return 0;

        List<Character> source = catTeam ? allCats : allEnemies;
        float centerX = center.transform.position.x;
        float worldMin = centerX - radius;
        float worldMax = centerX + radius;

        int added = 0;
        int startIndex = FindFirstIndexByX(source, worldMin);
        for (int i = startIndex; i < source.Count; i++)
        {
            Character character = source[i];
            if (character == null) continue;
            float x = character.transform.position.x;
            if (x > worldMax) break;
            if (x < worldMin) continue;
            if (!IsValidTeamMember(character, catTeam, exclude)) continue;
            if (!includeUndetectable && IsCharacterUndetectable(character)) continue;
            buffer.Add(character);
            added++;
        }

        // 隐身单位不一定在 allCats/allEnemies 里（和 FillTeamCharacters 同理），得单独并一遍。
        if (includeUndetectable)
        {
            foreach (Character character in undetectableCharacters)
            {
                if (!IsValidTeamMember(character, catTeam, exclude)) continue;
                float x = character.transform.position.x;
                if (x < worldMin || x > worldMax) continue;
                if (buffer.Contains(character)) continue;
                buffer.Add(character);
                added++;
            }
        }

        return added;
    }

    private bool IsValidTeamMember(Character character, bool catTeam, Character exclude)
    {
        if (character == null || character == exclude) return false;
        if (character.gameObject == null || !character.gameObject.activeInHierarchy) return false;
        if (character.IsCat() != catTeam) return false;
        if (character is CatBase || character is DogeBase) return false;
        return true;
    }

    /// <summary>
    /// 填充 attacker 的全部敌对单位（含敌方基地塔）到 buffer，返回数量。用于全体直接伤害类技能。
    /// </summary>
    public int FillOpponentsWithBase(Character attacker, List<Character> buffer)
    {
        if (buffer == null) return 0;
        buffer.Clear();
        if (attacker == null) return 0;

        bool attackerIsCat = attacker.IsCat();
        // 敌对阵营的普通单位
        List<Character> source = attackerIsCat ? allEnemies : allCats;
        for (int i = 0; i < source.Count; i++)
        {
            Character c = source[i];
            if (c == null || c == attacker) continue;
            if (c.gameObject == null || !c.gameObject.activeInHierarchy) continue;
            buffer.Add(c);
        }
        // 敌对阵营的基地塔
        Character tower = attackerIsCat ? (Character)dogeTower : catTower;
        if (tower != null && tower.gameObject != null && tower.gameObject.activeInHierarchy && !buffer.Contains(tower))
        {
            buffer.Add(tower);
        }
        return buffer.Count;
    }

    /// <summary>
    /// 返回 attacker 最前方的敌对单位（含敌方基地塔）；没有则返回 null。用于单体直接伤害类技能。
    /// </summary>
    public Character GetFrontmostOpponent(Character attacker)
    {
        if (attacker == null) return null;
        bool attackerIsCat = attacker.IsCat();
        List<Character> source = attackerIsCat ? allEnemies : allCats;

        Character best = null;
        float bestX = 0f;
        for (int i = 0; i < source.Count; i++)
        {
            Character c = source[i];
            if (c == null || c == attacker) continue;
            if (c.gameObject == null || !c.gameObject.activeInHierarchy) continue;
            float x = c.transform.position.x;
            // 猫向左攻击，最前方=x最小；敌人向右攻击，最前方=x最大。
            if (best == null || (attackerIsCat ? x < bestX : x > bestX))
            {
                best = c;
                bestX = x;
            }
        }

        // 若没有普通敌人，退化到敌方基地塔。
        if (best == null)
        {
            Character tower = attackerIsCat ? (Character)dogeTower : catTower;
            if (tower != null && tower.gameObject != null && tower.gameObject.activeInHierarchy) best = tower;
        }
        return best;
    }

    public void NotifyCharacterStatePulse(Character character, EmotionBattleState state)
    {
        if (!CanDriveEmotion(character)) return;
        if (state != EmotionBattleState.attack && state != EmotionBattleState.kb) return;

        EmotionRuntimeState rt = EnsureEmotionState(character);
        rt.lastState = state;

        float now = Time.time;
        if (now < rt.nextAvailableAt) return;

        float chance = state == EmotionBattleState.kb ? KbEmotionImmediateChance : AttackEmotionImmediateChance;
        BattlefieldEmotionPressure pressure = BuildBattlefieldPressure(character.IsCat() ? allCats : allEnemies, character.IsCat() ? allEnemies : allCats);
        chance *= GetStatePulseChanceMultiplier(character, rt, state, pressure);
        if (UnityEngine.Random.value > Mathf.Clamp01(chance)) return;

        TrySpawnEmotion(character, state, rt, pressure);
    }

    public void NotifyCharacterDamaged(Character character, float damageRatio)
    {
        if (!CanDriveEmotion(character)) return;
        EmotionRuntimeState rt = EnsureEmotionState(character);
        float ratio = Mathf.Clamp01(damageRatio);
        rt.recentDamageRatio = Mathf.Max(rt.recentDamageRatio, ratio);
        rt.stress = Mathf.Clamp01(rt.stress + ratio * 0.55f);
    }

    /// <summary>
    /// 每帧更新所有角色的目标列表
    /// </summary>
    private void FixedUpdate()
    {
        frameCounter++;
        // 光环 tick 必须按物理帧 1:1 计数：它自己按 TickInterval 错峰，而租约时长（LeaseFrames）
        // 是以物理帧为单位的。如果放到下面的整表 gate 之后，实际间隔会被 updateFrameInterval 再放大一倍，
        // 和租约时长持平，效果就会在「过期」和「续租」之间抖动。
        // 代价是这里读到的列表可能比整表 tick 晚一帧：位置只差一帧的位移（亚像素），
        // 且 null / 失活目标在 AppendCharactersInRange 里本来就会跳过，可以接受。
        AuraTicker.Tick();
        if (frameCounter < updateFrameInterval) return;
        frameCounter = 0;

        // 清理已销毁的角色引用（但保留Base单位，Base单位全局不可删除）
        allCats.RemoveAll(c => c == null);
        allEnemies.RemoveAll(c => c == null);
        catProjectiles.RemoveAll(p => p == null);
        enemyProjectiles.RemoveAll(p => p == null);
        catWaves.RemoveAll(w => w == null);
        enemyWaves.RemoveAll(w => w == null);
        catSurges.RemoveAll(s => s == null);
        enemySurges.RemoveAll(s => s == null);
        deathMarkedCharacters.RemoveWhere(c => c == null || c.gameObject == null || !c.gameObject.activeInHierarchy);
        undetectableCharacters.RemoveWhere(c => c == null || c.gameObject == null || !c.gameObject.activeInHierarchy);
        if (catTower == null || !catTower.gameObject) catTower = null;
        if (dogeTower == null || !dogeTower.gameObject) dogeTower = null;

        // 按x轴位置排序（优化：只在位置变化较大时重新排序）
        SortCharactersByX(allCats);
        SortCharactersByX(allEnemies);
        SortCharactersByX(catProjectiles);
        SortCharactersByX(enemyProjectiles);

        // 更新所有猫的目标（根据Friendly模式选择目标列表）
        UpdateTargetsForCharacters(allCats);
        
        // 更新所有敌人的目标（根据Friendly模式选择目标列表）
        UpdateTargetsForCharacters(allEnemies);

        // 更新所有投射物的目标（投射物只攻击敌对阵营）
        UpdateTargetsForProjectiles(catProjectiles, allEnemies);
        UpdateTargetsForProjectiles(enemyProjectiles, allCats);

        UpdateEmotionSystem();
    }

    /// <summary>
    /// 按x轴位置排序角色列表
    /// 使用插入排序：角色每帧移动极小，列表几乎总是有序，插入排序在近乎有序的数据上接近O(n)，
    /// 且避免了List.Sort的比较器委托分配与每次比较的transform.position原生调用。
    /// </summary>
    private void SortCharactersByX(List<Character> characters)
    {
        if (characters == null) return;
        int count = characters.Count;
        for (int i = 1; i < count; i++)
        {
            Character key = characters[i];
            float keyX = key != null ? key.transform.position.x : float.NegativeInfinity;
            int j = i - 1;
            while (j >= 0)
            {
                Character other = characters[j];
                float otherX = other != null ? other.transform.position.x : float.NegativeInfinity;
                if (otherX <= keyX) break;
                characters[j + 1] = other;
                j--;
            }
            characters[j + 1] = key;
        }
    }

    /// <summary>
    /// 为角色列表更新目标（根据Friendly模式自动选择目标列表）
    /// </summary>
    private void UpdateTargetsForCharacters(List<Character> attackers)
    {
        foreach (var attacker in attackers)
        {
            if (attacker == null || !attacker.gameObject.activeInHierarchy) continue;
            
            // 根据Friendly模式选择正确的目标列表
            bool isFriendly = friendlyModes.TryGetValue(attacker, out bool friendly) && friendly;
            bool isCat = attacker.IsCat();
            
            List<Character> targetList = isFriendly
                ? (isCat ? allCats : allEnemies)      // Friendly模式：同阵营
                : (isCat ? allEnemies : allCats);     // 非Friendly模式：敌对阵营
            
            UpdateTargetsForCharacter(attacker, targetList, !isFriendly);
        }
    }

    /// <summary>
    /// 供未注册到allCats/allEnemies中的角色（如BaseCharacter替身）主动刷新目标。
    /// 这样它可以攻击，但仍不会被常规目标系统当作受击对象。
    /// </summary>
    public void RefreshTargetsForCharacter(Character attacker)
    {
        if (attacker == null || attacker.gameObject == null || !attacker.gameObject.activeInHierarchy) return;

        bool isFriendly = friendlyModes.TryGetValue(attacker, out bool friendly) && friendly;
        bool isCat = attacker.IsCat();
        List<Character> targetList = isFriendly
            ? (isCat ? allCats : allEnemies)
            : (isCat ? allEnemies : allCats);

        UpdateTargetsForCharacter(attacker, targetList, !isFriendly);
    }

    /// <summary>
    /// 为投射物列表更新目标（投射物只攻击敌对阵营）
    /// </summary>
    private void UpdateTargetsForProjectiles(List<Character> projectiles, List<Character> targetList)
    {
        foreach (var projectile in projectiles)
        {
            if (projectile == null || !projectile.gameObject.activeInHierarchy) continue;
            UpdateTargetsForCharacter(projectile, targetList, true);
        }
    }

    /// <summary>
    /// 立即刷新投射物目标（单帧判定用）
    /// </summary>
    public void RefreshTargetsForProjectile(Character projectile)
    {
        if (projectile == null) return;

        List<Character> targets = projectile.IsCat() ? allEnemies : allCats;
        UpdateTargetsForCharacter(projectile, targets, true);
    }

    /// <summary>
    /// 移除离目标最近的敌方 WaveUnit（仅影响敌方波动，不影响己方波动）。
    /// </summary>
    public bool TryRemoveNearestIncomingWaveUnit(Character target)
    {
        if (target == null) return false;
        bool targetIsCat = target.IsCat();
        List<WaveUnit> incomingWaves = targetIsCat ? enemyWaves : catWaves;
        if (incomingWaves == null || incomingWaves.Count == 0) return false;

        WaveUnit nearest = null;
        float bestSqr = float.MaxValue;
        Vector3 targetPos = target.transform.position;
        for (int i = 0; i < incomingWaves.Count; i++)
        {
            WaveUnit wave = incomingWaves[i];
            if (wave == null || wave.gameObject == null || !wave.gameObject.activeInHierarchy) continue;
            float sqr = (wave.transform.position - targetPos).sqrMagnitude;
            if (sqr < bestSqr)
            {
                bestSqr = sqr;
                nearest = wave;
            }
        }

        if (nearest == null) return false;
        incomingWaves.Remove(nearest);
        if (targetIsCat) enemyProjectiles.Remove(nearest);
        else catProjectiles.Remove(nearest);
        Destroy(nearest.gameObject);
        return true;
    }

    /// <summary>
    /// 为单个角色更新目标列表（基于x轴距离）
    /// </summary>
    private void UpdateTargetsForCharacter(Character attacker, List<Character> potentialTargets, bool includeTowers)
    {
        if (attacker == null || potentialTargets == null) return;

        // KB状态下不参与判定，直接清空Targets
        if (attacker.IsOnKB())
        {
            // tempTargets 是复用缓冲，必须先清空，否则会把上一个角色的目标列表塞给被击退单位。
            tempTargets.Clear();
            UpdateCharacterTargets(attacker, tempTargets, null);
            return;
        }

        // 注意：目标列表已经在UpdateTargetsForCharacters中根据Friendly模式选择好了
        // 这里不需要再次检查阵营，直接使用传入的目标列表即可
        
        // 获取当前范围（SetCharacterAttackRange已写入方向后的相对范围）
        if (!attackRanges.TryGetValue(attacker, out Vector2 currentRange))
        {
            // 确保有默认检测范围（这里不能用 SetCharacterAttackRange，否则会递归回到本方法）
            WriteAttackRange(attacker, 0, attacker.DetectionRange);
            currentRange = attackRanges[attacker];
        }
        float nearRange = currentRange.x;
        float farRange = currentRange.y;

        float minRange = Mathf.Min(nearRange, farRange);
        float maxRange = Mathf.Max(nearRange, farRange);
        
        // 清空临时列表
        tempTargets.Clear();
        
        // 使用二分查找优化：找到可能范围内的目标
        // 由于列表已按x排序，可以快速定位范围
        // 注意：目标列表已经在UpdateTargetsForCharacters中根据Friendly模式选择好了，这里不需要再次检查阵营
        float attackerX = attacker.transform.position.x;
        float worldMin = attackerX + minRange;
        float worldMax = attackerX + maxRange;
        int startIndex = FindFirstIndexByX(potentialTargets, worldMin);
        for (int i = startIndex; i < potentialTargets.Count; i++)
        {
            Character target = potentialTargets[i];
            if (target == null || target == attacker) continue; // 跳过自己和null
            if (!target.gameObject.activeInHierarchy) continue;
            // if (target.GetHealth() <= 0) continue;
            float targetX = target.transform.position.x;
            if (targetX > worldMax)
            {
                break;
            }
            if (targetX < worldMin) continue;
            if (target.IsOnKB()) continue; // KB状态不参与判定
            bool targetUndetectable = IsCharacterUndetectable(target);
            if (targetUndetectable && !attacker.CanTargetUndetectable()) continue;
            tempTargets.Add(target);
        }

        Character baseTarget = includeTowers ? GetEnemyBaseTarget(attacker, minRange, maxRange) : null;
        
        // 更新角色的Targets列表
        UpdateCharacterTargets(attacker, tempTargets, baseTarget);
    }

    private Character GetEnemyBaseTarget(Character attacker, float minRange, float maxRange)
    {
        Character tower = attacker.IsCat() ? dogeTower : catTower;
        if (tower == null) return null;
        if (!tower.gameObject.activeInHierarchy) return null;
        if (IsCharacterUndetectable(tower)) return null;
        return IsTargetInRange(attacker, tower, minRange, maxRange) ? tower : null;
    }

    private void TryAddTowerTarget(Character attacker, Character tower, float minRange, float maxRange)
    {
        if (tower == null || tower == attacker) return;
        if (!tower.gameObject.activeInHierarchy) return;
        if (IsCharacterUndetectable(tower)) return;
        if (tempTargets.Contains(tower)) return;
        if (IsTargetInRange(attacker, tower, minRange, maxRange))
        {
            tempTargets.Add(tower);
        }
    }

    private bool IsTargetInRange(Character attacker, Character target, float minRange, float maxRange)
    {
        float attackerX = attacker.transform.position.x;
        float worldMin = attackerX + minRange;
        float worldMax = attackerX + maxRange;

        // 塔不是单点：猫塔命中区间为 [catTowerX, +∞)，狗塔命中区间为 (-∞, dogeTowerX]
        if (target is CatBase)
        {
            return worldMax >= target.transform.position.x;
        }
        if (target is DogeBase)
        {
            return worldMin <= target.transform.position.x;
        }

        float targetX = target.transform.position.x;
        return targetX >= worldMin && targetX <= worldMax;
    }

    /// <summary>
    /// 更新角色的Targets列表（保持与原有接口兼容）
    /// </summary>
    private void UpdateCharacterTargets(Character character, List<Character> newTargets, Character baseTarget)
    {
        if (character == null) return;
        tempTargetGameObjects.Clear();
        for (int i = 0; i < newTargets.Count; i++)
        {
            Character target = newTargets[i];
            if (target == null) continue;
            GameObject go = target.gameObject;
            if (go == null || !go.activeInHierarchy) continue;
            tempTargetGameObjects.Add(go);
        }

        // 更新Targets列表
        character.Targets.Clear();
        character.Targets.AddRange(tempTargetGameObjects);
        character.BaseTarget = baseTarget != null ? baseTarget.gameObject : null;

        if (character.BaseTarget != null && !character.BaseTarget.activeInHierarchy)
            character.BaseTarget = null;
    }

    /// <summary>
    /// 获取角色在指定范围内的所有目标（用于攻击范围判定）
    /// 目前无调用者，保留备用。入参与 SetCharacterAttackRange 一致：策划填的正数，内部 /100 换算，
    /// 方向由 IsCat 决定。过滤条件也与整表 tick 的 UpdateTargetsForCharacter 保持一致。
    /// </summary>
    public List<Character> GetTargetsInRange(Character attacker, float nearRange, float farRange)
    {
        if (attacker == null) return new List<Character>();

        bool isCat = attacker.IsCat();
        bool isFriendly = friendlyModes.TryGetValue(attacker, out bool friendly) && friendly;

        // 根据Friendly模式选择目标列表
        List<Character> targets = isFriendly
            ? (isCat ? allCats : allEnemies)  // Friendly模式：同阵营
            : (isCat ? allEnemies : allCats); // 非Friendly模式：敌对阵营

        List<Character> result = new List<Character>();

        float near = nearRange / 100f;
        float far = farRange / 100f;
        float minRange = isCat ? -Mathf.Max(near, far) : Mathf.Min(near, far);
        float maxRange = isCat ? -Mathf.Min(near, far) : Mathf.Max(near, far);

        float attackerX = attacker.transform.position.x;
        float worldMin = attackerX + minRange;
        float worldMax = attackerX + maxRange;
        int startIndex = FindFirstIndexByX(targets, worldMin);
        for (int i = startIndex; i < targets.Count; i++)
        {
            Character target = targets[i];
            if (target == null || target == attacker) continue;
            if (!target.gameObject.activeInHierarchy) continue;
            float targetX = target.transform.position.x;
            if (targetX > worldMax) break;
            if (targetX < worldMin) continue;
            if (target.IsOnKB()) continue; // KB状态不参与判定
            bool targetUndetectable = IsCharacterUndetectable(target);
            if (targetUndetectable && !attacker.CanTargetUndetectable()) continue;
            result.Add(target);
        }

        if (!isFriendly)
        {
            if (attacker.IsCat())
                TryAddRangeTowerResult(attacker, dogeTower, minRange, maxRange, result);
            else
                TryAddRangeTowerResult(attacker, catTower, minRange, maxRange, result);
        }
        
        return result;
    }

    private void TryAddRangeTowerResult(Character attacker, Character tower, float minRange, float maxRange, List<Character> result)
    {
        if (tower == null || tower == attacker) return;
        if (!tower.gameObject.activeInHierarchy) return;
        if (IsCharacterUndetectable(tower)) return;
        if (result.Contains(tower)) return;
        if (IsTargetInRange(attacker, tower, minRange, maxRange))
        {
            result.Add(tower);
        }
    }

    private void UpdateEmotionSystem()
    {
        // 关了表情系统就连每帧的队伍 tick 都不走，EnsureEmotionSprites 也就永不执行，
        // 开局那几次 Resources.LoadAll<Sprite> 一并省掉。
        if (GameOptions.NoBattleEmotion) return;
        float now = Time.time;
        ProcessTeamEmotionTick(allCats, allEnemies, ref catEmotionTick, now);
        ProcessTeamEmotionTick(allEnemies, allCats, ref enemyEmotionTick, now);
    }

    private void ProcessTeamEmotionTick(List<Character> allies, List<Character> enemies, ref TeamEmotionTickContext teamTick, float now)
    {
        if (allies == null || allies.Count == 0) return;
        if (now < teamTick.nextTickAt) return;

        BattlefieldEmotionPressure pressure = BuildBattlefieldPressure(allies, enemies);
        int aliveAllies = pressure.aliveAllies;
        if (aliveAllies <= 0)
        {
            teamTick.nextTickAt = now + TeamTickMaxSeconds;
            return;
        }

        int attempts = Mathf.Clamp(1 + aliveAllies / 8 + Mathf.RoundToInt(pressure.battleIntensity * 2f), 1, 8);
        for (int i = 0; i < attempts; i++)
        {
            Character candidate = PickRandomAliveCharacter(allies);
            if (!CanDriveEmotion(candidate)) continue;

            EmotionRuntimeState rt = EnsureEmotionState(candidate);
            EmotionBattleState state = ResolveEmotionState(candidate);
            rt.lastState = state;
            rt.stress = Mathf.Clamp01(rt.stress * 0.98f);

            // Attack/KB are handled by immediate pulse path on state entry.
            if (state == EmotionBattleState.attack || state == EmotionBattleState.kb) continue;
            if (now < rt.nextAvailableAt) continue;

            float chance = GetPeriodicTriggerChance(candidate, state, rt, pressure);
            if (UnityEngine.Random.value <= chance)
            {
                TrySpawnEmotion(candidate, state, rt, pressure);
            }
        }

        float teamDensity = Mathf.Clamp01(aliveAllies / 18f);
        float next = Mathf.Lerp(TeamTickMaxSeconds, TeamTickMinSeconds, teamDensity);
        next *= Mathf.Lerp(1f, 0.58f, pressure.battleIntensity);
        teamTick.nextTickAt = now + UnityEngine.Random.Range(next * 0.9f, next * 1.2f);
    }

    private bool TrySpawnEmotion(Character character, EmotionBattleState state, EmotionRuntimeState rt, BattlefieldEmotionPressure pressure)
    {
        if (!PlayEmotionEffect(character, state))
        {
            // 播放失败（缺贴图/缺预制体）时也要推进冷却，否则冷却闸门永远不生效，
            // 每次进入攻击态都会重新走一遍全场压力统计。
            rt.nextAvailableAt = Time.time + EmotionSpawnFailRetrySeconds;
            return false;
        }

        float cooldown = GetNextEmotionCooldownSeconds(state, rt, pressure);
        rt.nextAvailableAt = Time.time + cooldown;
        rt.recentDamageRatio *= 0.45f;
        rt.stress *= 0.7f;
        return true;
    }

    private bool PlayEmotionEffect(Character character, EmotionBattleState state)
    {
        if (character == null) return false;
        Sprite icon = PickRandomEmotionSprite(state);
        if (icon == null) return false;

        EmotionEmoji emoji = RentEmoji();
        if (emoji == null) return false;

        Transform follow = character.transform;
        emoji.transform.SetParent(follow, false);
        emoji.transform.localPosition = Vector3.zero;
        emoji.transform.localRotation = Quaternion.identity;
        Vector3 scale = emoji.transform.localScale;
        scale.x = character.IsCat() ? 1f : -1f;
        emoji.transform.localScale = scale;
        emoji.SetSortingBase(emojiSortingCursor);
        emojiSortingCursor = (emojiSortingCursor + 2) % EmojiSortingWindow;
        emoji.Show(icon, character.topPositionY + 3, EmotionLifeSeconds, RecycleEmoji);
        return true;
    }

    private Sprite PickRandomEmotionSprite(EmotionBattleState state)
    {
        EnsureEmotionSprites();
        int index = (int)state;
        if (emotionSpritesByState == null || index < 0 || index >= emotionSpritesByState.Length)
            index = (int)EmotionBattleState.other;
        Sprite[] pack = emotionSpritesByState[index];
        if (pack == null || pack.Length == 0) return null;
        return pack[UnityEngine.Random.Range(0, pack.Length)];
    }

    private void EnsureEmotionSprites()
    {
        if (emotionSpritesByState != null) return;
        int stateCount = 5;
        emotionSpritesByState = new Sprite[stateCount][];
        for (int i = 0; i < stateCount; i++)
        {
            Sprite[] loaded = Resources.LoadAll<Sprite>(EmotionSpriteRoot + i);
            emotionSpritesByState[i] = loaded != null ? loaded : Array.Empty<Sprite>();
        }
    }

    private EmotionEmoji RentEmoji()
    {
        while (emojiPool.Count > 0)
        {
            EmotionEmoji pooled = emojiPool.Dequeue();
            if (pooled != null) return pooled;
        }

        if (emojiPrefab == null) emojiPrefab = Resources.Load<GameObject>(EmotionPrefabPath);
        if (emojiPrefab == null)
        {
            if (!emojiPrefabWarned)
            {
                emojiPrefabWarned = true;
                Debug.LogWarning($"[Emotion] Missing prefab Resources/{EmotionPrefabPath}");
            }
            return null;
        }

        GameObject go = Instantiate(emojiPrefab, transform);
        go.SetActive(false);
        EmotionEmoji emoji = go.GetComponent<EmotionEmoji>();
        if (emoji == null) emoji = go.AddComponent<EmotionEmoji>();
        return emoji;
    }

    private void RecycleEmoji(EmotionEmoji emoji)
    {
        if (emoji == null) return;
        if (emoji.transform.parent == transform && !emoji.gameObject.activeSelf) return;
        emoji.RecycleNow();
        emoji.transform.SetParent(transform, false);
        emojiPool.Enqueue(emoji);
    }

    private void RecycleEmojisOn(Character character)
    {
        if (character == null) return;
        EmotionEmoji[] emojis = character.GetComponentsInChildren<EmotionEmoji>(true);
        for (int i = 0; i < emojis.Length; i++) RecycleEmoji(emojis[i]);
    }

    private float GetPeriodicTriggerChance(Character character, EmotionBattleState state, EmotionRuntimeState rt, BattlefieldEmotionPressure pressure)
    {
        float baseChance = state switch
        {
            EmotionBattleState.walk => 0.125f,
            EmotionBattleState.idle => 0.10f,
            EmotionBattleState.other => 0.085f,
            _ => 0.05f
        };

        float advantage = pressure.advantage;
        float stateMoodMul = 1f;
        if (state == EmotionBattleState.walk || state == EmotionBattleState.idle)
        {
            stateMoodMul += Mathf.Max(0f, advantage) * 0.9f;
            stateMoodMul += Mathf.Max(0f, -advantage) * 0.25f;
        }
        else
        {
            stateMoodMul += Mathf.Max(0f, -advantage) * 0.95f;
        }

        float damageMul = 1f + rt.recentDamageRatio * 1.4f;
        float stressMul = 1f + rt.stress * 0.9f;
        float chance = baseChance * stateMoodMul * damageMul * stressMul;
        chance *= Mathf.Lerp(1f, 1.5f, pressure.battleIntensity);

        // Higher pressure yields slightly denser emotion feedback.
        chance *= Mathf.Lerp(0.92f, 1.22f, 1f - Mathf.Clamp01(character.GetHealth() / Mathf.Max(1f, character.GetMaxHealth())));
        return Mathf.Clamp01(chance);
    }

    private float GetNextEmotionCooldownSeconds(EmotionBattleState state, EmotionRuntimeState rt, BattlefieldEmotionPressure pressure)
    {
        float cd = UnityEngine.Random.Range(EmotionCooldownMinSeconds, EmotionCooldownMaxSeconds);
        cd *= Mathf.Lerp(1f, 0.65f, rt.stress);
        cd *= Mathf.Lerp(1f, 0.7f, rt.recentDamageRatio);
        if (state == EmotionBattleState.kb) cd *= 0.85f;
        if (state == EmotionBattleState.attack) cd *= 0.9f;
        cd *= Mathf.Lerp(1f, 0.55f, pressure.battleIntensity);
        return Mathf.Clamp(cd, 1.6f, 18f);
    }

    private float GetStatePulseChanceMultiplier(Character character, EmotionRuntimeState rt, EmotionBattleState state, BattlefieldEmotionPressure pressure)
    {
        float mul = 1f;
        float advantage = pressure.advantage;
        if (state == EmotionBattleState.attack)
        {
            mul *= 1f + Mathf.Max(0f, advantage) * 0.35f;
            mul *= 1f + Mathf.Max(0f, -advantage) * 0.2f;
        }
        else if (state == EmotionBattleState.kb)
        {
            mul *= 1f + Mathf.Max(0f, -advantage) * 0.65f;
            mul *= 1f + rt.recentDamageRatio * 0.8f;
        }
        mul *= 1f + rt.stress * 0.35f;
        mul *= Mathf.Lerp(1f, 1.3f, pressure.battleIntensity);
        return mul;
    }

    private EmotionBattleState ResolveEmotionState(Character character)
    {
        if (character == null) return EmotionBattleState.other;
        if (character.IsOnKB()) return EmotionBattleState.kb;
        if (character.IsOnAttack()) return EmotionBattleState.attack;

        bool hasTarget = (character.Targets != null && character.Targets.Count > 0) || character.BaseTarget != null;
        if (hasTarget) return EmotionBattleState.idle;
        if (Mathf.Abs(character.GetRealSpeed()) > 0) return EmotionBattleState.walk;
        return EmotionBattleState.other;
    }

    private BattlefieldEmotionPressure BuildBattlefieldPressure(List<Character> allies, List<Character> enemies)
    {
        // allies == allCats 是区分两支队伍的唯一依据（spawnAdv 的符号也靠它），缓存沿用同样的判定。
        bool forCats = allies == allCats;
        int frame = Time.frameCount;
        if (forCats)
        {
            if (catPressureFrame == frame) return catPressureCache;
            catPressureCache = ComputeBattlefieldPressure(allies, enemies, true);
            catPressureFrame = frame;
            return catPressureCache;
        }

        if (enemyPressureFrame == frame) return enemyPressureCache;
        enemyPressureCache = ComputeBattlefieldPressure(allies, enemies, false);
        enemyPressureFrame = frame;
        return enemyPressureCache;
    }

    private BattlefieldEmotionPressure ComputeBattlefieldPressure(List<Character> allies, List<Character> enemies, bool forCats)
    {
        CountAliveAndMaxHealth(allies, out int allyCount, out float allyMaxHealth);
        CountAliveAndMaxHealth(enemies, out int enemyCount, out float enemyMaxHealth);

        int totalCount = Mathf.Max(1, allyCount + enemyCount);
        float countAdv = (allyCount - enemyCount) / (float)totalCount;

        float totalMaxHealth = Mathf.Max(1f, allyMaxHealth + enemyMaxHealth);
        float maxHealthAdv = (allyMaxHealth - enemyMaxHealth) / totalMaxHealth;

        float signedSpawnPower = cumulativeCatSpawnPower - cumulativeEnemySpawnPower;
        float spawnPowerNorm = Mathf.Max(1f, cumulativeCatSpawnPower + cumulativeEnemySpawnPower);
        float spawnAdvGlobal = Mathf.Clamp(signedSpawnPower / spawnPowerNorm, -1f, 1f);
        float spawnAdv = forCats ? spawnAdvGlobal : -spawnAdvGlobal;

        float battleElapsed = Mathf.Max(0f, Time.time - battleStartTime);
        float battleIntensity = Mathf.Clamp01(battleElapsed / EmotionLateBattleRampSeconds);

        float earlyWeight = Mathf.Lerp(0.75f, 0.25f, battleIntensity);
        float lateCountWeight = Mathf.Lerp(0.25f, 0.75f, battleIntensity);
        float hpWeight = 0.35f;
        float advantage = spawnAdv * earlyWeight + countAdv * lateCountWeight + maxHealthAdv * hpWeight;
        advantage = Mathf.Clamp(advantage, -1f, 1f);

        return new BattlefieldEmotionPressure
        {
            aliveAllies = allyCount,
            aliveEnemies = enemyCount,
            allyMaxHealthTotal = allyMaxHealth,
            enemyMaxHealthTotal = enemyMaxHealth,
            countAdvantage = countAdv,
            hpAdvantage = maxHealthAdv,
            spawnAdvantage = spawnAdv,
            advantage = advantage,
            battleIntensity = battleIntensity
        };
    }

    private void CountAliveAndMaxHealth(List<Character> list, out int count, out float totalMaxHealth)
    {
        count = 0;
        totalMaxHealth = 0f;
        if (list == null) return;
        for (int i = 0; i < list.Count; i++)
        {
            Character c = list[i];
            if (!CanDriveEmotion(c)) continue;
            count++;
            totalMaxHealth += Mathf.Max(1f, c.GetMaxHealth());
        }
    }

    private Character PickRandomAliveCharacter(List<Character> list)
    {
        if (list == null || list.Count == 0) return null;
        int start = UnityEngine.Random.Range(0, list.Count);
        for (int i = 0; i < list.Count; i++)
        {
            Character c = list[(start + i) % list.Count];
            if (CanDriveEmotion(c)) return c;
        }
        return null;
    }

    private bool CanDriveEmotion(Character character)
    {
        return !GameOptions.NoBattleEmotion
               && character != null
               && character.gameObject != null
               && character.gameObject.activeInHierarchy
               && !(character is CatBase)
               && !(character is DogeBase)
               && character.EM != null;
    }

    private EmotionRuntimeState EnsureEmotionState(Character character)
    {
        if (!emotionStates.TryGetValue(character, out EmotionRuntimeState rt) || rt == null)
        {
            rt = new EmotionRuntimeState
            {
                nextAvailableAt = Time.time + UnityEngine.Random.Range(1.2f, 3.8f),
                lastState = EmotionBattleState.other,
                recentDamageRatio = 0f,
                stress = 0f
            };
            emotionStates[character] = rt;
        }
        return rt;
    }

    /// <summary>
    /// 设置更新频率（性能调优）
    /// </summary>
    public void SetUpdateInterval(int frames)
    {
        updateFrameInterval = Mathf.Max(1, frames);
    }

    public bool IsTargetInCurrentRange(Character attacker, Character target)
    {
        if (attacker == null || target == null) return false;
        if (!attackRanges.TryGetValue(attacker, out Vector2 currentRange))
        {
            // 纯查询，不该有重搜副作用，所以走 WriteAttackRange。
            WriteAttackRange(attacker, 0, attacker.DetectionRange);
            currentRange = attackRanges[attacker];
        }
        float minRange = Mathf.Min(currentRange.x, currentRange.y);
        float maxRange = Mathf.Max(currentRange.x, currentRange.y);
        return IsTargetInRange(attacker, target, minRange, maxRange);
    }
    private static int FindFirstIndexByX(List<Character> characters, float worldMin)
    {
        int low = 0;
        int high = characters.Count - 1;
        while (low <= high)
        {
            int mid = (low + high) >> 1;
            Character c = characters[mid];
            float x = c != null ? c.transform.position.x : float.NegativeInfinity;
            if (x < worldMin) low = mid + 1;
            else high = mid - 1;
        }
        return Mathf.Clamp(low, 0, characters.Count);
    }

    private sealed class EmotionRuntimeState
    {
        public float nextAvailableAt;
        public EmotionBattleState lastState;
        public float recentDamageRatio;
        public float stress;
    }

    private struct BattlefieldEmotionPressure
    {
        public int aliveAllies;
        public int aliveEnemies;
        public float allyMaxHealthTotal;
        public float enemyMaxHealthTotal;
        public float countAdvantage;
        public float hpAdvantage;
        public float spawnAdvantage;
        public float advantage;
        public float battleIntensity;
    }

    private struct TeamEmotionTickContext
    {
        public float nextTickAt;
    }

    /// <summary>
    /// 清理所有注册的角色（场景切换时调用）
    /// </summary>
    public void ClearAll()
    {
        allCats.Clear();
        allEnemies.Clear();
        catTower = null;
        dogeTower = null;
        catProjectiles.Clear();
        enemyProjectiles.Clear();
        catWaves.Clear();
        enemyWaves.Clear();
        catSurges.Clear();
        enemySurges.Clear();
        attackRanges.Clear();
        friendlyModes.Clear();
        undetectableCharacters.Clear();
        deathMarkedCharacters.Clear();
        emotionStates.Clear();
        catEmotionTick = new TeamEmotionTickContext();
        enemyEmotionTick = new TeamEmotionTickContext();
        emojiSortingCursor = 0;
        cumulativeCatSpawnPower = 0f;
        cumulativeEnemySpawnPower = 0f;
        battleStartTime = Time.time;
    }
}
