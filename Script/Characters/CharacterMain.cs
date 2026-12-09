using System;
using System.Collections.Generic;
using UnityEngine;

//[RequireComponent(typeof(BoxCollider2D))]
public abstract partial class Character : MonoBehaviour
{
    /* ====== ֻ���������� ====== */
    public string NameCode { get; protected set; }
    public bool IsEliteUnit { get; private set; }
    public bool IsOppositeUnit { get; private set; }
    public float Power { get; private set; } = 1f;
    public float TreasureBonus => treasureBonus;
    public UnitIdentity SpawnIdentity { get; private set; }
    public int SpawnUaOrder { get; private set; }
    public int SpawnAdOrder { get; private set; }
    public bool SkipDestroyCombatAccounting { get; private set; }
    /// <summary>这只单位的数值里是否已经叠了本能。变身时靠它决定新形态要不要一起继承。</summary>
    public bool HasTalent { get; private set; }
    protected float treasureBonus = 1f;
    public float topPositionY { get; private set; } = 0f;
    /// <summary>
    /// 进入攻击姿态所需的单位目标数。默认 1（即原来的 Targets.Count &gt; 0）。
    /// 基地不计入；有基地时仍会开打。int.MaxValue 表示永不因单位开打。
    /// </summary>
    protected int attackStartMinTargets = 1;

    /* ====== ս������ ====== */
    [Header("Combat")]
    public int Health;
    public int KB;
    public int Speed;
    public int Reload;
    public int DetectionRange;
    public int Cost;
    public int Cooldown;

    /* ====== �������� ====== */
    public List<AttackType> ATKTypes;
    public ATKInfo[] atkInfos;
    public bool areaATK;
    public int atkDuration;

    /* ====== �������� ====== */
    public Traits traits;
    public SubTraits subtraits;
    public Careers career;
    public AgainstCareer againstCareer;
    public DamageRelatedEffect DRE;
    public CharacterEffect[] characterEffects;
    public CharacterAbility[] characterAbilities;
    public AttackTypeResistance[] atkTypeResis;
    public CharacterEffect[] effectResistances;

    /* ====== ����ʱ���� ====== */
    protected int level = 1;
    protected float maxHealth;
    protected float realHealth;
    protected int[] realDamage;
    protected int animateStep = 0;
    protected int realKBtimes;
    protected int realSpeed;
    protected int realReload;
    protected float hardness;
    protected float ATK_muiltipier = 1f;
    protected float MAX_muiltipier = 1f;
    protected float skillfactor = 1f;

    /* ====== ������� ====== */
    [System.Obsolete("不再使用碰撞箱，改用CharacterTargetManager统一管理")]
    protected BoxCollider2D volumeBox;
    [System.Obsolete("不再使用碰撞箱，改用CharacterTargetManager统一管理")]
    protected BoxCollider2D attackBox;
    protected int animatedframes = 0;
    protected bool onKB = false;
    protected bool onATK = false;
    protected bool onCurse = false;
    private bool cancelAttackStartRequested = false;
    private bool undetectableByTargeting = false;
    private bool canTargetUndetectable = false;
    private bool skipTargetRegistration = false;
    private bool ignoreBaseTarget = false;
    public bool[] effectMarkedSlots = new bool[5];
    private Dictionary<string, int> extraAnimIndices;
    protected float startingY = 1;
    protected Coroutine coroutineKB = null;
    public EffectManager EM;



    /* ====== �������ڣ�����ʵ�֣� ====== */
    public abstract void InitializeCharacter();
    public abstract void UpdateAnimation();
    public abstract float GetFactor();

    /// <summary>
    /// 猫咪等级对生命/攻击的倍率。1 级为 1。50 级及以前每级 +0.2，与旧线性公式一致；
    /// 50 级以后每级只 +0.05，接在 50 级的 10.8 后面。
    /// </summary>
    public static float GetLevelStatMultiplier(int level)
    {
        if (level < 1) level = 1;
        const int fullGrowthLevel = 50;
        if (level <= fullGrowthLevel) return 0.8f + 0.2f * level;
        return 0.8f + 0.2f * fullGrowthLevel + 0.05f * (level - fullGrowthLevel);
    }

    /// <summary>
    /// 与生命/攻击相同的战斗数值倍率：猫咪为宝物加成 * <see cref="GetLevelStatMultiplier"/> * Power，敌人为 strengthenRate * Power（关卡百分比）。
    /// </summary>
    public float GetCombatStatMultiplier()
    {
        if (IsCat()) return treasureBonus * GetLevelStatMultiplier(level) * Power;
        float strengthen = this is EnemyCharacter enemy ? enemy.strengthenRate : 1f;
        return strengthen * Power;
    }

    public void SetExtraAnimIndices(Dictionary<string, int> map)
    {
        extraAnimIndices = map;
    }

    public int GetExtraAnimIndex(string key)
    {
        if (extraAnimIndices != null && extraAnimIndices.TryGetValue(key, out int index)) return index;
        return -1;
    }

    public void RequestCancelAttackStart() => cancelAttackStartRequested = true;
    public bool ConsumeAttackStartCancelRequest()
    {
        if (!cancelAttackStartRequested) return false;
        cancelAttackStartRequested = false;
        return true;
    }
    public void SetUndetectableByTargeting(bool value) => undetectableByTargeting = value;
    public bool IsUndetectableByTargeting() => undetectableByTargeting;
    public void SetCanTargetUndetectable(bool value) => canTargetUndetectable = value;
    public bool CanTargetUndetectable() => canTargetUndetectable;
    public void SetSkipTargetRegistration(bool value) => skipTargetRegistration = value;
    public bool ShouldSkipTargetRegistration() => skipTargetRegistration;
    /// <summary>
    /// 置 true 后本单位永远不会把敌方基地当目标（<see cref="CharacterTargetManager"/> 在发
    /// BaseTarget 的那一步直接跳过）。由 <c>Aux_IgnoreBase</c> 能力写入。
    /// </summary>
    public void SetIgnoreBaseTarget(bool value) => ignoreBaseTarget = value;
    public bool IgnoreBaseTarget() => ignoreBaseTarget;
    public bool HasAbility(AbilityName abilityName)
    {
        if (characterAbilities == null) return false;
        for (int i = 0; i < characterAbilities.Length; i++)
        {
            CharacterAbility ability = characterAbilities[i];
            if (ability == null) continue;
            if (ability.name == abilityName) return true;
        }
        return false;
    }
    public bool IsOnAttack() => onATK;
    public void SetOppositeUnit(bool opposite) => IsOppositeUnit = opposite;
    public void SetSpawnIdentity(UnitIdentity identity) => SpawnIdentity = identity;
    public void SetSpawnVisualOrders(int uaOrder, int adOrder)
    {
        SpawnUaOrder = uaOrder;
        SpawnAdOrder = adOrder;
    }
    public void MarkSkipDestroyCombatAccounting() => SkipDestroyCombatAccounting = true;
    public void MarkTalentApplied() => HasTalent = true;
    public bool ShouldRecordProficiency() => IsCat() && !IsOppositeUnit;
    public int CombatLevel => level;

    public void CacheTopPositionY()
    {
        float maxY = float.NegativeInfinity;
        Transform[] all = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            Transform t = all[i];
            if (t == null || t == transform) continue;
            float y = t.localPosition.y;
            if (y > maxY) maxY = y;
        }
        topPositionY = float.IsNegativeInfinity(maxY) ? 0f : maxY;
    }
}
public static class AnimatorFrameTool
{
    public static int GetCurrentFrame(Animator animator, int layerIndex = 0)
    {
        if (!animator) return 0;

        AnimatorStateInfo stateInfo = animator.GetCurrentAnimatorStateInfo(layerIndex);
        AnimatorClipInfo[] clipInfo = animator.GetCurrentAnimatorClipInfo(layerIndex);

        if (clipInfo.Length == 0) return 0;

        AnimationClip clip = clipInfo[0].clip;
        float normalized = stateInfo.normalizedTime % 1f;   // 0~1 �Ľ���
        int totalFrames = Mathf.RoundToInt(clip.length * clip.frameRate);
        int currentFrame = Mathf.FloorToInt(normalized * totalFrames);

        return currentFrame;
    }
}
