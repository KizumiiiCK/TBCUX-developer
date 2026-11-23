using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class UnitDeployer : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
{
    // UI elements
    [SerializeField] private Image Proficiency_Mark;
    //
    public string unitCode = "00000";
    private UnitIdentity identity;
    private int unitCost = 0;
    private int cd = 1;
    private int t = 0;
    private bool deployEnabled = false;
    private int treasure_count = 0;
    private bool isGuest = false;
    private int lvl = 1;
    private bool talentApplied = false;
    private Vector2 catBasePosition=Vector2.zero;
    //
    private Button btn;
    [SerializeField] private KiPanel deployPanel;
    [SerializeField] private Image blackShade;
    [SerializeField] private TMP_Text cost_txt;
    /// <summary>放置音效。不填就在 Awake 里自取本体上的 AudioSource。</summary>
    [SerializeField] private AudioSource deploySfx;
    /// <summary>可选：出战格子上的等级显示。不填就只是不显示，其余照常。</summary>
    [SerializeField] private TMP_Text level_txt;
    private LevelController LI;
    private CharacterData CD;
    private AnimDecryptPack characterDecryptedFiles;
    private bool isRuntimeInitialized;
    private float cachedShadeFill = -1f;
    private bool cachedEnoughMoney;
    private bool cachedDeployAvailable;
    private int moneyCheckFrameCounter = 0;
    private const int MoneyCheckIntervalFrames = 2;
    private int timeWrapperBoostsLeft;
    private bool timeWrapperCycleStarted;

    // ===== 长按武装自动放置 =====
    // 高难度下炮灰单位可能每 2 秒就要点一次，长按 1 秒就让它自己放。
    private const float AutoHoldSeconds = 1f;
    // 按压缩放：按下先跳到 PressStartScale（看得见），再涨到 PressMaxScale（表进度）。
    // 放大后溢出会被右邻格子盖住，已确认接受——调格子尺寸/间距来收尾，
    // 所以这里绝不能用 SetAsLastSibling() 提权：SetupCatDeployersNormal 靠
    // Deployers.GetChild(i) 按索引发单位，而 ExitPlot 会二次调用它，改顺序会让格子错位。
    private const float PressStartScale = 1.05f;
    private const float PressMaxScale = 1.2f;
    private const float ReleaseSeconds = 0.1f;

    private bool autoArmed;
    private bool pressActive;
    private float pressHeldSeconds;
    private float pressVisualScale = 1f;
    private Vector3 baseScale = Vector3.one;
    /// <summary>本次点击已被拦截（长按武装 / 武装期间取消），随后的 Button.onClick 不要真的放置。</summary>
    private bool suppressClick;
    private Color shadeOriginalColor = new Color(0f, 0f, 0f, 0.5882353f);
    // 淡蓝（#00FFFF）而不是金色：战场上暖色元素太多，金色淹在里面认不出来。
    private static readonly Color AutoShadeCyan = new Color(0f, 1f, 1f, 0.5882353f);
    private static readonly Color AutoCostCyan = new Color(0f, 1f, 1f);

    public bool IsAutoArmed => autoArmed;

    // Start is called before the first frame update
    void Start()
    {
        EnsureLevelControllerReference();
    }

    private void Awake()
    {
        // 必须在 Awake 缓存：SetupDeployer / OnDisable 都会拿它复位缩放，
        // 而前者可能在外层先于 Start 执行。
        baseScale = transform.localScale;
        if (blackShade != null) shadeOriginalColor = blackShade.color;
        // 放置音效改由脚本播（原来是预制体 Button.m_OnClick 上的一条 AudioSource.Play 持久化调用）。
        // 持久化调用在运行时监听器之前执行且不关心结果，所以钱不够/人口满的点击也会响一声；
        // 收进代码后手动和自动共用同一条路径，那个缺陷也一并消失。
        if (deploySfx == null) deploySfx = GetComponent<AudioSource>();
    }

    // ===== 长按与缩放反馈 =====
    // 必须用 Update + unscaledDeltaTime：固定步长下暂停（timeScale=0）根本不跑，
    // 2 倍速时又会把 1 秒变成 0.5 秒。
    private void Update()
    {
        UpdatePressVisual();
    }

    private void UpdatePressVisual()
    {
        // 暂停（timeScale=0）与剧情（isPloting）期间不接受长按：不要在暂停菜单里把格子武装起来。
        if (pressActive && (Time.timeScale <= 0.1f || (LI != null && LI.isPloting)))
        {
            pressActive = false;
            pressHeldSeconds = 0f;
        }

        if (pressActive)
        {
            pressHeldSeconds += Time.unscaledDeltaTime;
            if (pressHeldSeconds >= AutoHoldSeconds)
            {
                // 按满就立刻生效，不等松手：都长按到这份上了，意图已经很明确。
                // 先置 pressActive=false，于是缩放立刻回弹，而且玩家真正松手时
                // OnPointerUp 会被开头那句 !pressActive 直接退掉，
                // 不会把这次松手误认为“武装期间的点击”而把刚武装的状态取消。
                pressActive = false;
                pressHeldSeconds = 0f;
                SetAutoArmed(!autoArmed);
                // 松手那一下仍会触发 Button.onClick，必须拦。
                // 解除武装的场景里 autoArmed 已经是 false，Deploy() 里那道门拦不住，只能靠这个标志。
                suppressClick = true;
            }
            else
            {
                float t = Mathf.Clamp01(pressHeldSeconds / AutoHoldSeconds);
                pressVisualScale = Mathf.Lerp(PressStartScale, PressMaxScale, t);
            }
        }
        else if (pressVisualScale <= 1f)
        {
            // 静止时不碰 transform，避免每帧白写一次 localScale。
            return;
        }
        else
        {
            pressVisualScale = Mathf.MoveTowards(
                pressVisualScale, 1f, (PressMaxScale - 1f) * Time.unscaledDeltaTime / ReleaseSeconds);
        }
        transform.localScale = baseScale * pressVisualScale;
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        suppressClick = false;
        if (!deployEnabled) return;
        pressActive = true;
        pressHeldSeconds = 0f;
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        // 长按满 1 秒那一帧已经把 pressActive 置 false 并完成武装了，这里直接退。
        if (!pressActive) return;
        pressActive = false;

        // 武装期间点击 = 取消，即使此刻恰好可放置也不放：
        // 自动模式下玩家本来就不需要手动放，一致性比“点了一下就放”重要。
        // 注意这里不能靠 btn.interactable 拦：自动期间它绝大多数时间都是 false，
        // 而 Button 在 interactable=false 时根本不处理指针事件（这正是取消点击能进来的原因），
        // 所以拦截只能落在 Deploy() 里。
        if (autoArmed)
        {
            SetAutoArmed(false);
            suppressClick = true;
        }
    }

    /// <summary>按住后拖出格子：放弃长按，但不取消已武装的自动。</summary>
    public void OnPointerExit(PointerEventData eventData)
    {
        pressActive = false;
        pressHeldSeconds = 0f;
    }

    private void OnDisable()
    {
        pressActive = false;
        pressHeldSeconds = 0f;
        pressVisualScale = 1f;
        transform.localScale = baseScale;
        suppressClick = false;
        SetAutoArmed(false);
    }

    private void SetAutoArmed(bool armed)
    {
        if (autoArmed == armed) return;
        autoArmed = armed;
        // 遮罩颜色：黑是冷却幕，淡蓝是自动装填中。alpha 保持预制体原值，
        // 冷却槽程的可读性不受影响。
        if (blackShade != null) blackShade.color = armed ? AutoShadeCyan : shadeOriginalColor;
        // 待命且钱不够时遮罩是隐形的（fillAmount 已经回 0），
        // 只能靠花费文字的颜色告诉玩家“自动还开着，在等钱”。
        if (cost_txt != null) MoneyColor(cachedEnoughMoney);
    }
    private void FixedUpdate()
    {
        if (!deployEnabled) return;
        if (!EnsureLevelControllerReference()) return;
        if (LI.isPloting) return;
        t++;
        float fill = 1 - Mathf.Clamp01((float)t / cd);
        if (Mathf.Abs(fill - cachedShadeFill) > 0.0001f)
        {
            blackShade.fillAmount = fill;
            cachedShadeFill = fill;
        }
        moneyCheckFrameCounter++;
        bool shouldCheckMoney = moneyCheckFrameCounter >= MoneyCheckIntervalFrames || t >= cd;
        bool enoughMoney = cachedEnoughMoney;
        if (shouldCheckMoney)
        {
            moneyCheckFrameCounter = 0;
            enoughMoney = LI.currentMoney >= unitCost;
            if (enoughMoney != cachedEnoughMoney)
            {
                cachedEnoughMoney = enoughMoney;
                MoneyColor(enoughMoney);
            }
        }
        bool canDeploy = t >= cd && enoughMoney;
        if (canDeploy != cachedDeployAvailable)
        {
            cachedDeployAvailable = canDeploy;
            DeployAvailable(canDeploy);
        }
        // 自动放置：直接用刚刚算好的 canDeploy，不另写一套条件。
        // 人口满时不需特判：Deploy() 先查 CanDeployACat() 再 DeployCost()，不会白扣钱。
        if (autoArmed && canDeploy) DeployInternal();
    }
    public void SetupDeployer(string code, int treasureCount, int proficency, int teambonus, int forceLevel = -1, float costMultiplier = 1f)
    {
        EnsureLevelControllerReference();
        // 重设格子（含 ExitPlot 后的二次调用）必须清掉自动：上一轮的自动不该跟到新单位身上。
        SetAutoArmed(false);
        pressActive = false;
        pressHeldSeconds = 0f;
        pressVisualScale = 1f;
        suppressClick = false;
        if (baseScale != Vector3.zero) transform.localScale = baseScale;
        btn = GetComponent<Button>();
        if (deployPanel == null) deployPanel = GetComponent<KiPanel>();
        catBasePosition = GameObject.Find("CatBase").transform.position;
        unitCode = code;
        isRuntimeInitialized = false;
        talentApplied = false;
        characterDecryptedFiles = null;
        timeWrapperBoostsLeft = 0;
        timeWrapperCycleStarted = false;
        if (!CharacterPlacer.TryParse(code, true, out identity) || !identity.IsValid)
        {
            Debug.LogWarning($"No such code for deploy: {code}");
            deployEnabled = false; btn.interactable = false; cost_txt.text = string.Empty;
            SetLevelText(0);
            SetProficiencyMark(0);
            return;
        }
        CharacterData loaded = CharacterPlacer.LoadData(identity);
        if (loaded == null) {
            deployEnabled = false;
            btn.interactable = false;
            cost_txt.text = string.Empty;
            SetLevelText(0);
            SetProficiencyMark(0);
            return;
        }
        else
        {
            CD = loaded;
            deployEnabled = true;
            btn.onClick.RemoveListener(Deploy);
            btn.onClick.AddListener(Deploy);
        }
        Image icon=GetComponent<Image>();
        icon.sprite = CharacterPlacer.LoadIcon(identity);
        // forceLevel 只覆盖等级（关卡限制/测试关总会传入 >= 1）。
        // 本能必须单独读存档，否则那条「读等级」的 else 永远进不去，解锁了也叠不上。
        CharacterUpgradeSave.UpgradeDetails ud = null;
        if (!identity.IsOpposite && identity.AssetIsCat && identity.CharacterCode.Length >= 4)
        {
            try { ud = CharacterUpgradeSave.GetDetails(identity.CharacterCode.Substring(0, 4)); }
            catch { }
        }
        if (forceLevel >= 1) lvl = forceLevel;
        else if (ud != null)
        {
            lvl = ud.TotalLevel();
            if (lvl < 1) lvl = 1;
        }
        else lvl = 1;
        SetLevelText(lvl);
        //treasure_bonus = 1 + 1.5f * (RewardingSystem.GetAmount(RewardName.WorldTreasures) / 150f);
        treasure_count = treasureCount;
        cachedShadeFill = -1f;
        int appliedProficiency = identity.IsOpposite ? 0 : proficency;
        SetProficiencyMark(appliedProficiency);
        if (appliedProficiency > 0) CD.Health = (int)(CD.Health * (1.05f + 0.02f * teambonus));
        if (appliedProficiency > 1) for(int i = 0; i < CD.atkInfos.Length; i++) CD.atkInfos[i].ATK *= 1.05f + 0.02f * teambonus;
        if (appliedProficiency > 2) CD.Cost = CD.Cost * 93 / 100;
        // 本能放在熟练度之后，三阶段起才叠。数值类 buff 会改 Cost / Cooldown，所以花费和恢复要在叠完再读。
        if (ud != null && ud.talent_unlocked) ApplyTalent();
        unitCost = CD.Cost;
        CD.Cost = unitCost;
        cd = (int)(CD.Cooldown * (2.5f - 1.5f * treasure_count / 150f));
        t = cd;
        cachedEnoughMoney = LI != null && LI.currentMoney >= unitCost;
        cachedDeployAvailable = t >= cd && cachedEnoughMoney;
        moneyCheckFrameCounter = 0;
        MoneyColor(cachedEnoughMoney);
        DeployAvailable(cachedDeployAvailable);
        cost_txt.text = unitCost + " $";
        ApplyRarityFrameColor();
    }

    /// <summary>
    /// 把本能叠到 CD 上。CD 是 CharacterVisualLoader.LoadCharacterData 给的副本，可以安全就地改。
    /// 本能资源在角色根目录（和 upgrade 同级），没做出来的角色读不到就当没有，不报错。
    /// 一、二阶段直接返回：本能从三阶段才生效。
    ///
    /// 「战斗时不使用本能」挡在这里而不是调用点：不叠就不会打 talentApplied，
    /// 下游（变身继承、暂停查看面板）全靠 Character.HasTalent 判断，于是自动跟着一致。
    /// </summary>
    private void ApplyTalent()
    {
        if (GameOptions.BattleNoInstinct) return;
        if (CD == null) return;
        if (!TalentData.CanApplyToForm(identity.CharacterCode)) return;
        TalentData talent = TalentData.Load(identity.CharacterCode);
        if (talent == null) return;
        talent.ApplyTo(CD);
        talentApplied = true;
    }

    /// <summary>等级传 0 表示这个格子没装上角色，清空显示而不是写 "Lv. 0"。</summary>
    private void SetLevelText(int level)
    {
        if (level_txt == null) return;
        level_txt.text = level > 0 ? $"Lv. {level}" : string.Empty;
    }

    public void SetProficiencyMark(int lvl)
    {
        if (lvl <= 0 || lvl > 4)
        {
            Proficiency_Mark.gameObject.SetActive(false);
        }
        else
        {
            Proficiency_Mark.gameObject.SetActive(true);
            Proficiency_Mark.sprite = StorageImageHelper.GetItemImageByOrder(lvl + 99);
        }
    }
    public int CooldownFrames => Mathf.Max(0, cd);

    public bool MatchesSpawn(UnitIdentity spawn)
    {
        return identity.IsValid && spawn.IsValid
            && identity.CharacterCode == spawn.CharacterCode
            && identity.IsOpposite == spawn.IsOpposite;
    }

    public void ResetCoolDown()
    {
        t = 0;
        cachedShadeFill = -1f;
        cachedDeployAvailable = false;
        moneyCheckFrameCounter = 0;
        DeployAvailable(false);
    }

    public bool ReduceRecovery(int frames)
    {
        if (frames <= 0 || t <= 0) return false;
        int next = Mathf.Max(0, t - frames);
        if (next == t) return false;
        t = next;
        RefreshRecoveryVisual();
        return true;
    }

    public bool AddRecovery(int frames)
    {
        if (frames <= 0 || cd <= 0) return false;
        int next = Mathf.Min(cd, t + frames);
        if (next == t) return false;
        t = next;
        RefreshRecoveryVisual();
        return true;
    }

    public bool ApplyCatTimeWrapperBonus(int cycleLength, int bonusPercent)
    {
        if (cycleLength <= 0) return false;
        if (!timeWrapperCycleStarted)
        {
            timeWrapperCycleStarted = true;
            timeWrapperBoostsLeft = cycleLength;
        }
        if (timeWrapperBoostsLeft > 0)
        {
            bool changed = AddRecovery(CooldownFrames * Mathf.Max(0, bonusPercent) / 100);
            timeWrapperBoostsLeft--;
            return changed;
        }
        timeWrapperBoostsLeft = cycleLength;
        return false;
    }

    private void RefreshRecoveryVisual()
    {
        if (cd > 0 && blackShade != null)
        {
            float fill = 1f - Mathf.Clamp01((float)t / cd);
            blackShade.fillAmount = fill;
            cachedShadeFill = fill;
        }
        bool enoughMoney = cachedEnoughMoney;
        bool canDeploy = t >= cd && enoughMoney;
        if (canDeploy != cachedDeployAvailable)
        {
            cachedDeployAvailable = canDeploy;
            DeployAvailable(canDeploy);
        }
    }
    public void GuestMark() => isGuest = true;
    public void LockByRestriction()
    {
        // 被限制锁住的格子不能留在自动状态：deployEnabled=false 之后 FixedUpdate 不再跑，
        // 自动会静默地永远等下去，而金色又还亮着，看起来像卡了。
        SetAutoArmed(false);
        pressActive = false;
        pressHeldSeconds = 0f;
        deployEnabled = false;
        if (btn == null) btn = GetComponent<Button>();
        if (btn != null) btn.interactable = false;
        if (blackShade != null) blackShade.fillAmount = 1f;
    }
    /// <summary>Button.onClick 入口。只在这里拦点击：长按/取消排掉的点击不能真的放。
    /// 自动走 <see cref="DeployInternal"/>，不然下面那句 autoArmed 判断会把自动永远拦死。</summary>
    private void Deploy()
    {
        // 本次点击已经被长按/取消逻辑拦截了，别再放一个。
        if (suppressClick)
        {
            suppressClick = false;
            return;
        }
        // 武装期间不手动放置：取消统一走点击，避免“想取消结果放了一个”。
        if (autoArmed) return;
        DeployInternal();
    }

    private void DeployInternal()
    {
        if (!EnsureLevelControllerReference()) return;
        if (LI.isPloting) return;
        if (!LI.CanDeployACat()) return;
        if (!EnsureRuntimeInitialized()) return;
        if (!LI.DeployCost(unitCost)) return;
        if (!LI.DeployACat())
        {
            LI.AddMoney(unitCost);
            return;
        }
        ResetCoolDown();
        // 抽一条深度线，席位号由 LevelController 累加发放（敌我共用一套），不再随机占位。
        int visualLayer = Random.Range(0, LevelController.VisualLayerCount);
        int visualOrder = visualLayer * LevelController.VisualLayerStride + LI.NextVisualSlot(visualLayer);
        float deviationY = -visualLayer / 10f;
        GameObject spawned = CharacterPlacer.Place(
            identity,
            CD,
            characterDecryptedFiles,
            catBasePosition + new Vector2(0.5f, deviationY),
            LI,
            lvl,
            treasure_count,
            1f,
            visualOrder,
            visualOrder);
        // 本能是在 SetupDeployer 里就叠进 CD 的，这里只是把「叠过」这件事记到单位身上，
        // 变身的时候好照着给新形态补上，免得战斗中再去读一次存档。
        if (spawned != null)
        {
            Character deployed = spawned.GetComponent<Character>();
            if (deployed != null)
            {
                if (talentApplied) deployed.MarkTalentApplied();
                TimeWrapper_Cat wrapper = deployed.GetPassive<TimeWrapper_Cat>();
                if (wrapper != null) wrapper.OnPlacedByDeployer(this, deployed);
            }
        }
        DeployAvailable(false);
        // 音效放在所有早退检查之后：钱不够/人口满的点击不再白响一声。
        // 自动放置走的也是这条路，所以手动和自动的反馈完全一致。
        PlatformAudio.PlaySfx(deploySfx);
        if (isGuest) { gameObject.SetActive(false); }
        if (!identity.IsOpposite) LI.RecordProficency_Deploy(identity.CharacterCode);
    }

    private bool EnsureRuntimeInitialized()
    {
        if (isRuntimeInitialized) return true;
        if (CD == null) return false;

        if (!CD.UNITYAnimated)
        {
            characterDecryptedFiles = CharacterPlacer.Decrypt(identity, CD);

            if (characterDecryptedFiles == null) return false;
        }

        isRuntimeInitialized = true;
        return true;
    }
    private bool EnsureLevelControllerReference()
    {
        if (LI != null) return true;
        GameObject levelInitializer = GameObject.Find("Level Initializer");
        if (levelInitializer == null) return false;
        LI = levelInitializer.GetComponent<LevelController>();
        return LI != null;
    }
    private void DeployAvailable(bool a)
    {
        if (btn.interactable == a) return;
        btn.interactable = a;
    }
    private void MoneyColor(bool enough)
    {
        // 武装期间固定淡蓝，表达“自动开着，钱一到就放”。
        if (autoArmed && cost_txt != null)
        {
            if (cost_txt.color != AutoCostCyan) cost_txt.color = AutoCostCyan;
            return;
        }
        Color targetColor = enough ? Color.white : Color.red;
        if (cost_txt.color == targetColor) return;
        cost_txt.color = targetColor;
    }

    private void ApplyRarityFrameColor()
    {
        if (deployPanel == null) return;

        int rarity = 0;
        int outfitType = 10;
        if (identity.AssetIsCat && !string.IsNullOrEmpty(identity.CharacterCode) && identity.CharacterCode.Length > 0)
        {
            rarity = Mathf.Clamp(identity.CharacterCode[0] - '0', 0, 6);
            outfitType = rarity + 1;
        }
        else
        {
            rarity = 10;
        }
        deployPanel.SetOutfit(KiOutfit.Border, outfitType);
        deployPanel.ApplyFrameColor(UXPref.GetRarityFrameColor(rarity));
    }
    public CharacterData GetCharacterData() => CD;
}
