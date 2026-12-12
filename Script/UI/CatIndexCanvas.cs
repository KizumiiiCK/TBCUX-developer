using System.Collections;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.Localization.SmartFormat;
using UnityEngine.Localization.SmartFormat.Core.Parsing;
using UnityEngine.UI;

public class CatIndexCanvas : UICanvasMain
{
    private GameObject mainCamera;
    public int rality = 0;
    public string current_code = "000";
    public int current_tire = 0;
    public int current_level = 1;
    public CharacterProficiency current_prof = null;
    private GameObject current_display_character;
    [SerializeField] private Image[] Char_Rarity_Btns = new Image[4];
    [SerializeField] private Button Animation_switch_btn;
    [SerializeField] private Button Show_info_btn;
    [SerializeField] private Button GoToEquip_btn;
    /// <summary>
    /// 打开过滤面板。
    ///
    /// <para>
    /// 字段名没改：它原本是「隐藏未拥有」按钮，过滤器把那个功能吸收了。
    /// Unity 的 Inspector 引用按字段名存，改名会丢引用，而这个按钮在三个页面上都要重拖一次。
    /// </para>
    /// </summary>
    [SerializeField] private Button ToggleUnowned_btn;
    //Upgrade
    [SerializeField] private KiButton Upgrade_btn;
    private RewardName cateyeConsuming = RewardName.Cateye_EX;
    private int cateyeConsume_Amount = 0;
    //Tire Up
    [SerializeField] private KiButton TireUp_btn;
    [SerializeField] private EvolveComfirm EvolveComfirmCanvas;
    //Talent
    [SerializeField] private KiButton Talent_btn;
    /// <summary>没填就从 Resources/UI/FunctionalPanels/TalentUnlockBoard 兜底加载。</summary>
    [SerializeField] private GameObject TalentUnlockBoardPrefab;
    private const string TalentUnlockBoardPath = "UI/FunctionalPanels/TalentUnlockBoard";
    private TalentUnlockBoard talentBoard;
    protected bool TireUp_itemNeeded = true;
    protected RewardName[] TireUp_consumeItems = new RewardName[6];
    protected int[] TireUp_consumeAmount = new int[6];
    //Legend Ticket Exchange
    [SerializeField] private Button LegendExchange_btn;
    /// <summary>按钮上的文字框。没填就在 InitializeButtons 里往子物体找一个。</summary>
    [SerializeField] private TMP_Text LegendExchange_text;
    //UI elements
    [SerializeField] private Button Prof_btn;
    [SerializeField] private FrameCurrencyItem upgradeCostXpItem;
    [SerializeField] private FrameCurrencyItem upgradeCostCatEyeItem;
    [SerializeField] private TMP_Text current_level_text;
    [SerializeField] private TMP_Text name_txt;
    [SerializeField] private Image background;
    [SerializeField] private GameObject character_info_board;
    [SerializeField] private Material ghostMaterialTemplate;
    [Header("Instantiators")]
    //private static Vector3 scroll_gap = new Vector3(0, -200, 0);
    [SerializeField] private RectTransform HeadIcon_ScrollingArea;
    [SerializeField] private ScrollRect HeadIconScrollRect;
    [SerializeField] private GameObject CatHeadIcon;
    [SerializeField] private IndexViewer IV;
    [SerializeField] private int headIconColumns = 1;
    [SerializeField] private float iconStepX = 200f;
    [SerializeField] private float iconStepY = 200f;
    [SerializeField] private int preloadRows = 2;
    [Tooltip("分帧绑定时每帧最多新绑几个头像。调小更顺但铺满更慢。")]
    [SerializeField] private int headIconBindPerFrame = 8;
    //[SerializeField] private CustomScrollbar scrollbar_setting;
    [SerializeField] private GameObject indexUnit;
    [SerializeField] private GameObject ProficiencyTable;
    [Header("Main Controllers")]
    private BaseCanvas baseCanvas;
    //
    private bool UnityAnimated = false;
    private int current_animation_num = 0;
    private int playableAnimCount = 4;
    int upgrade_cost = 0;
    private bool upgradeLock = true;
    private CharacterProficiency proficiency;
    /// <summary>当前角色的 upgrade 资源。ShowCertainCharacter 已经加载过一份，别再 LoadSync 第二次。</summary>
    private TotalUpgradeCost currentUpgradeCost;
    private readonly List<int> runtimeExtraCurrencyIds = new List<int>();

    /// <summary>
    /// 当前列表里的角色。条目自带 rarity，所以列表天然支持混排（PR2 的过滤结果需要）；
    /// PR1 阶段里它的内容仍然是单一稀有度，行为与以前一致。
    /// </summary>
    private readonly List<UnitFilterIndexAsset.CatEntry> currentListEntries = new List<UnitFilterIndexAsset.CatEntry>();

    /// <summary>上一次推给 FrameUI 的额外货币 id，用来跳过内容没变的刷新。</summary>
    private readonly List<int> lastPushedCurrencyIds = new List<int>();

    private bool virtualListReady = false;

    /// <summary>
    /// OnEnter 在「首次打开」和「从子页面返回」两种时机都会调，得自己区分。
    /// </summary>
    private bool hasEnteredOnce = false;

    private VirtualizedScrollGrid<UnitFilterIndexAsset.CatEntry> headIconGrid;
    private CatBackgroundSwitcher backgroundSwitcher;
    private static readonly Color CostEnoughColor = new Color(1f, 1f, 0.5f, 1f);
    private static readonly Color CostInsufficientColor = new Color(1f, 0f, 0f, 1f);
    private static readonly Color UpgradeButtonEnabledColor = new Color(0.55f, 0.95f, 0.9f, 1f);
    private static readonly Color UpgradeButtonDisabledColor = new Color(1f, 0.72f, 0.72f, 1f);
    // 传说票直接兑换：只在 Uber Rare 页可用，一次一张。
    private const int LegendExchangeRarity = 4;
    private const RewardName LegendExchangeTicket = RewardName.Ticket_Legend;
    private const int LegendExchangeCost = 1;
    private const string LegendExchangeRedeemTextId = "id:LTRedeem";
    private const string LegendExchangeUnlockTextId = "id:LTUnlock";
    private const string LegendExchangePlusOneTextId = "id:LTPlusOne";
    private const string LegendExchangeMaxLabel = "MAX";
    // 本地化是异步回来的，先用 id 兜底，回调到了再重刷一次按钮文字。
    private string legendExchangeRedeemText = LegendExchangeRedeemTextId;
    private string legendExchangeUnlockText = LegendExchangeUnlockTextId;
    private string legendExchangePlusOneText = LegendExchangePlusOneTextId;
    /// <summary>已经点过一次、正在等第二次确认。任何一次刷新（换角色/换稀有度/兑换完成）都会清掉。</summary>
    private bool legendExchangeArmed = false;
    private bool returnToEquipMode = false;
    private bool isLoadingRarityCharacters = false;
    private Coroutine loadRarityRoutine;
    private Coroutine showCharacterRoutine;
    private Coroutine showTireRoutine;
    private const string EquipCanvasPrefab = "EquipCanvas";

    private static Dictionary<int, RewardName> CateyeConsume_rality = new Dictionary<int, RewardName>
    {
        { 0, RewardName.Cateye_EX},
        { 1, RewardName.Cateye_EX},
        { 2, RewardName.Cateye_Rare},
        { 3, RewardName.Cateye_SuperRare},
        { 4, RewardName.Cateye_UberRare},
        { 5, RewardName.Cateye_Legend},
        { 6, RewardName.Cateye_UberRare}
    };

    // Start is called before the first frame update
    void Start()
    {
        //RewardingSystem.GainReward(RewardName.XP, 10000000);
        mainCamera = GameObject.Find("Main Camera");
        GetComponent<Canvas>().worldCamera=mainCamera.GetComponent<Camera>();
        baseCanvas=GameObject.Find("BaseCanvas").GetComponent<BaseCanvas>();
        InitializeVirtualizedHeadIconList();
        InitializeButtons();
        InitializeBackgroundSwitcher();
        UpdateBackground();
        ReloadFilteredCharacters();
    }

    /// <summary>
    /// 按当前过滤条件重建列表。
    /// </summary>
    /// <param name="resetScrollPosition">
    /// 条件变了就该回顶（列表内容已经不是同一批角色了），
    /// 但从别的页面返回时要保住滚动位置。
    /// </param>
    public void ReloadFilteredCharacters(bool resetScrollPosition = true)
    {
        if (isLoadingRarityCharacters) return;
        if (loadRarityRoutine != null) StopCoroutine(loadRarityRoutine);
        loadRarityRoutine = StartCoroutine(ReloadFilteredCharactersRoutine(resetScrollPosition));
    }

    private IEnumerator ReloadFilteredCharactersRoutine(bool resetScrollPosition)
    {
        SetRarityLoadingState(true);

        // 第一次进页会在这里读一次索引资源（几毫秒），之后恒为空操作。
        // 原先是每个稀有度都要 1000 次 LoadSync 试探图标才能凑出列表。
        yield return UnitFilterIndex.EnsureBuilt();

        CharacterFilterQuery.CollectCats(CharacterFilterSession.Cat, currentListEntries);

        if (virtualListReady)
        {
            // 分帧绑定：首屏同步，其余逐帧补。整个过程里 ScrollRect 是关的
            // （SetRarityLoadingState），玩家滚不动，不会看到铺到一半的列表。
            yield return headIconGrid.SetDataStaggered(currentListEntries, headIconBindPerFrame, resetScrollPosition);
        }

        loadRarityRoutine = null;
        // 必须先结束加载态：ShowCertainCharacter / ShowCertainCharInTire 在 isLoadingRarityCharacters 为 true 时会直接 return
        SetRarityLoadingState(false);
        if (currentListEntries.Count > 0)
        {
            // 过滤后列表里稀有度是混排的，该展示哪一只只能看首项。
            // RefreshFrameUICurrenciesForRarity 不在这里调：顶栏货币跟的是
            // 「当前展示角色的稀有度」，由 ShowCertainCharacter 负责。
            var first = currentListEntries[0];
            yield return ShowCertainCharacterRoutine(first.rarity, first.code);
        }
        else
        {
            current_code = string.Empty;
        }
        // 空列表时上面两步不会跑，按钮状态得在这里兜一次
        RefreshLegendExchangeButton();
    }

    /// <summary>
    /// 切换当前展示的角色。
    ///
    /// <para>
    /// <paramref name="rarity"/> 是显式传进来的，而不是用字段 rality：
    /// PR2 的过滤结果里不同稀有度的角色会混在一个列表里，那时 rality 就不再是
    /// 「当前页的稀有度」而是「当前展示角色的稀有度」。现在先把入口改对，
    /// PR1 里两者恒等，行为不变。
    /// </para>
    /// </summary>
    public void ShowCertainCharacter(int rarity, string char_code)
    {
        if (isLoadingRarityCharacters) return;
        if (showCharacterRoutine != null) StopCoroutine(showCharacterRoutine);
        showCharacterRoutine = StartCoroutine(ShowCertainCharacterRoutine(rarity, char_code));
    }

    private IEnumerator ShowCertainCharacterRoutine(int rarity, string char_code)
    {
        rality = rarity;
        current_code = char_code;
        // 猫眼种类和传说票都跟稀有度走，所以跟着「换展示角色」而不是「换页」刷。
        // 内部有 id 列表未变就跳过的短路，所以连点同稀有度的角色不会反复刷货币条。
        RefreshFrameUICurrenciesForRarity();

        var list = new BundledAddressables.PrewarmList();
        list.Add<TotalUpgradeCost>($"Units/Cat Units/{rality}/{current_code}/upgrade");
        for (int t = 0; t < 4; t++) list.Add<Sprite>(GetDeployIconAddress(rality, current_code, t));
        TalentData.AddToPrewarm(list, $"{rality}{current_code}");
        yield return BundledAddressables.PrewarmRoutine(list);

        CharacterUpgradeSave.UpgradeDetails UD = CharacterUpgradeSave.GetDetails($"{rality}{current_code}");
        bool[] unlocked = UD.tire_unlocked;
        current_level = UD.TotalLevel();
        current_tire = GetDefaultDisplayTire(unlocked);
        upgradeLock = !unlocked[0];

        bool enableTireButton = true;
        TotalUpgradeCost tuc = BundledAddressables.LoadSync<TotalUpgradeCost>($"Units/Cat Units/{rality}/{current_code}/upgrade");
        currentUpgradeCost = tuc;
        for (int i = 0; i < 4; i++)
        {
            Sprite headIcon = BundledAddressables.LoadSync<Sprite>(GetDeployIconAddress(rality, current_code, i));
            if (i > 0 && tuc != null && tuc.cost[i - 1].method == UpgradeMethod.unavailable)
            {
                Char_Rarity_Btns[i].gameObject.SetActive(false);
                continue;
            }
            if (headIcon == null)
            {
                Char_Rarity_Btns[i].gameObject.SetActive(false);
            }
            else
            {
                Char_Rarity_Btns[i].gameObject.SetActive(true);
                Char_Rarity_Btns[i].sprite = headIcon;
                Button b = Char_Rarity_Btns[i].GetComponent<Button>();
                b.interactable = enableTireButton;
                if (unlocked[i]) b.transform.GetChild(0).gameObject.SetActive(false);
                else { enableTireButton = false; b.transform.GetChild(0).gameObject.SetActive(true); }
            }
        }

        yield return ShowCertainCharInTireRoutine(current_tire, true);
        showCharacterRoutine = null;
    }

    private int GetDefaultDisplayTire(bool[] unlocked)
    {
        if (unlocked == null || unlocked.Length == 0) return 0;
        for (int i = unlocked.Length - 1; i >= 0; i--)
        {
            if (unlocked[i]) return i;
        }
        return 0;
    }

    public int GetCurrentCharacterDefaultTire()
    {
        CharacterUpgradeSave.UpgradeDetails ud = CharacterUpgradeSave.GetDetails($"{rality}{current_code}");
        return GetDefaultDisplayTire(ud.tire_unlocked);
    }
    public void ShowCertainCharInTire(int tire, bool resetAnimation=true)
    {
        if (isLoadingRarityCharacters) return;
        if (showTireRoutine != null) StopCoroutine(showTireRoutine);
        showTireRoutine = StartCoroutine(ShowCertainCharInTireRoutine(tire, resetAnimation));
    }

    private IEnumerator ShowCertainCharInTireRoutine(int tire, bool resetAnimation = true)
    {
        if (string.IsNullOrEmpty(current_code))
        {
            showTireRoutine = null;
            yield break;
        }

        current_tire = tire;
        string unitCode = $"{rality}{current_code}{tire}";
        string loadPath = $"Units/Cat Units/{rality}/{current_code}/{tire}/";

        var list = new BundledAddressables.PrewarmList();
        BattlePrewarm.AddUnit(list, true, unitCode);
        list.Add<TotalUpgradeCost>($"Units/Cat Units/{rality}/{current_code}/upgrade");
        yield return BundledAddressables.PrewarmRoutine(list);

        CharacterData CD = BundledAddressables.LoadSync<CharacterData>(loadPath + "data");
        if (CD == null)
        {
            Debug.LogWarning($"[CatIndexCanvas] Missing character data for {unitCode}");
            showTireRoutine = null;
            yield break;
        }

        if (resetAnimation)
        {
            Application.targetFrameRate = 30;
            if (current_display_character != null) DestroyImmediate(current_display_character.gameObject);
            current_display_character = CharacterSummoner.CreateACharacter(true, unitCode, true);
            if (current_display_character != null)
            {
                CharacterSummoner.SetCharacterPosition(current_display_character,
                    mainCamera.transform.position + new Vector3(CD.UNITYAnimated ? -2 : 0, -6, 10));
                CharacterVisualLoader.ResetAnimationOrderLayer(current_display_character, "UI", 3);
                current_display_character.transform.localScale = current_display_character.transform.localScale * 1.3f;
                UnityAnimated = CD.UNITYAnimated;
                if (UnityAnimated) current_display_character.transform.localScale *= 1.2f;
                current_animation_num = 0;
                playableAnimCount = CharacterVisualLoader.GetPlayableAnimCount(
                    current_display_character, UnityAnimated, true, unitCode, CD);
                CharacterVisualLoader.SwitchAnimation(current_display_character, UnityAnimated, current_animation_num);
            }
            LocalizationHelper.GetLocalizedText("UnitNames", unitCode, localizedText => name_txt.text = localizedText ?? unitCode);
        }

        CharacterUpgradeSave.UpgradeDetails ud = CharacterUpgradeSave.GetDetails($"{rality}{current_code}");
        string formCode = $"{rality}{current_code}{tire}";
        TalentData talent = ud.talent_unlocked && TalentData.CanApplyToForm(formCode)
            ? TalentData.Load(formCode)
            : null;
        IV.ShowCharacterDetails(ApplyTalentForDisplay(CD, talent), true, current_level, talent);
        CheckUpgradeAvailable(ud);
        showTireRoutine = null;
    }

    /// <summary>
    /// 已解锁本能、且当前正在看三阶段起的形态时，图鉴要看到叠加后的样子。
    /// 实现挪到了 TalentData.MergeForDisplay，和本能解锁面板共用同一条路径。
    /// </summary>
    private CharacterData ApplyTalentForDisplay(CharacterData source, TalentData talent)
        => TalentData.MergeForDisplay(source, talent);
    public void InitializeButtons()
    {
        Animation_switch_btn.onClick.AddListener(SwitchAnimation);
        Upgrade_btn.onClick.AddListener(UpgradeCharacter);
        TireUp_btn.onClick.AddListener(TireUpComfirm);
        Prof_btn.onClick.AddListener(ShowProfTable);
        EvolveComfirmCanvas.SetController(this);
        Show_info_btn.onClick.AddListener(InfoBoardDisplay);
        if (GoToEquip_btn != null) GoToEquip_btn.onClick.AddListener(OpenEquipFromCatIndex);
        if (ToggleUnowned_btn != null) ToggleUnowned_btn.onClick.AddListener(OpenCharacterFilter);
        if (LegendExchange_btn != null) LegendExchange_btn.onClick.AddListener(OnLegendExchangeClicked);
        if (Talent_btn != null) Talent_btn.onClick.AddListener(OnTalentClicked);
        // 普通 Button 没有自带 label，文字框没在 Inspector 里指就自己往子物体找一个。
        if (LegendExchange_text == null && LegendExchange_btn != null)
            LegendExchange_text = LegendExchange_btn.GetComponentInChildren<TMP_Text>(true);
        CacheLegendExchangeTexts();
        RefreshLegendExchangeButton();
    }

    private void OpenCharacterFilter()
    {
        if (isLoadingRarityCharacters) return;
        CharacterFilterBoard.Open(
            transform,
            this,
            CharacterFilterSession.Cat,
            new CharacterFilterBoard.Options
            {
                ShowRarityGroup = true,
                AllowUnlockedToggle = true,
                UseEnemySubTraitIcons = false,
                TotalCount = UnitFilterIndex.Cats.Count,
                HitCounter = c => CharacterFilterQuery.CountCats(c),
            },
            confirmed =>
            {
                CharacterFilterSession.Cat.CopyFrom(confirmed);
                ReloadFilteredCharacters();
            });
    }

    private void SetRarityLoadingState(bool loading)
    {
        isLoadingRarityCharacters = loading;
        if (ToggleUnowned_btn != null) ToggleUnowned_btn.interactable = !loading;
        if (HeadIconScrollRect != null) HeadIconScrollRect.enabled = !loading;
    }

    private void OpenEquipFromCatIndex()
    {
        if (FrameUI == null) return;
        FrameUI.OpenPage(EquipCanvasPrefab, null, null, FrameUIDisplayer.DoorAction.None);
    }

    private void SwitchAnimation()
    {
        if (current_display_character == null) return;
        int count = playableAnimCount > 0 ? playableAnimCount : 4;
        current_animation_num = (current_animation_num + 1) % count;
        CharacterVisualLoader.SwitchAnimation(current_display_character, UnityAnimated, current_animation_num);
    }
    private void UpgradeCharacter()
    {
        CharacterUpgradeSave.UpgradeCharacterByXP($"{rality}{current_code}");
        RewardingSystem.ConsumeItem(RewardName.XP, upgrade_cost);
        if (cateyeConsume_Amount > 0)
        {
            RewardingSystem.ConsumeItem(cateyeConsuming, cateyeConsume_Amount);
        }
        baseCanvas.UpdateCurrencies();
        ShowCertainCharInTire(current_tire, false);
        CheckUpgradeAvailable();
    }
    private void CheckUpgradeAvailable(CharacterUpgradeSave.UpgradeDetails details = null)
    {
        Debug.Log($"Try getting ID from Characters: {rality}{current_code}");
        CharacterUpgradeSave.UpgradeDetails UD = details ?? CharacterUpgradeSave.GetDetails($"{rality}{current_code}");
        current_level = UD.TotalLevel();
        upgrade_cost = (int)(UpgradeCost.XPcost[rality, UD.upgraded_level % 10] * (1 + UD.upgraded_level / 10 * 0.5f));
        cateyeConsuming = GetCateyeConsumeReward(rality);
        cateyeConsume_Amount = GetCateyeConsumeAmount(rality, UD.upgraded_level);
        bool XPenough = RewardingSystem.CheckItemIsEnough(RewardName.XP, upgrade_cost);
        bool EYEenough = cateyeConsume_Amount <= 0 || RewardingSystem.CheckItemIsEnough(cateyeConsuming, cateyeConsume_Amount);
        int xpRewardId = RewardingSystem.RewardNumMap[RewardName.XP];
        int catEyeRewardId = RewardingSystem.RewardNumMap[cateyeConsuming];
        if (CharacterUpgradeSave.XPUpgradeAvailable($"{rality}{current_code}"))
        {
            if (upgradeCostXpItem != null)
                upgradeCostXpItem.SetData(xpRewardId, upgrade_cost, XPenough ? CostEnoughColor : CostInsufficientColor);
            if (upgradeCostCatEyeItem != null)
                upgradeCostCatEyeItem.SetData(catEyeRewardId, cateyeConsume_Amount, EYEenough ? CostEnoughColor : CostInsufficientColor);
            if (upgradeLock) Upgrade_btn.interactable = false;
            else Upgrade_btn.interactable = XPenough && EYEenough;
        }
        else
        {
            if (upgradeCostXpItem != null) upgradeCostXpItem.SetData(xpRewardId, 0, CostEnoughColor);
            if (upgradeCostCatEyeItem != null) upgradeCostCatEyeItem.SetData(catEyeRewardId, 0, CostEnoughColor);
            Upgrade_btn.interactable = false;
        }
        current_level_text.text = $"LEVEL\n{UD.upgraded_level} + {UD.plus_level}";
        TireUp_btn.interactable = CheckTireUpAvailable($"{rality}{current_code}");
        if (Talent_btn != null) Talent_btn.interactable = TalentUnlockAvailable(UD);
        RefreshUpgradeButtonsVisual();
        // 换角色/换阶段都会走到这里，顺便把传说票按钮的文字和二次确认状态复位
        RefreshLegendExchangeButton();
        //
        // Proficiency
        current_prof = UD.proficiency;
        UD.proficiency.UpdateLevel();
        //current_prof = UD.proficiency.level;
        ////int current_prof_lvl = Random.Range(0,5);
        //current_prof.level = current_prof_lvl;
        Image pbi = Prof_btn.GetComponent<Image>();
        if (current_prof.level > 0)
        {
            pbi.sprite=StorageImageHelper.GetItemImageByOrder(current_prof.level + 99);
            pbi.color = Color.white;
        }
        else
        {
            pbi.sprite = StorageImageHelper.GetItemImageByOrder(100);
            pbi.color = new Color(0.5f, 0.5f, 0.5f);
        }
    }

    #region Tire Operation
    public void TireUpComfirm()
    {
        if (TireUp_consumeItems.Length == 0)
        {
            TireUpCurrentCharacter();
        }
        else
        {
            EvolveComfirmCanvas.gameObject.SetActive(true);
            EvolveComfirmCanvas.SetConsumeItems(TireUp_consumeItems, TireUp_consumeAmount);
        }
    }
    public void TireUpCurrentCharacter()
    {
        bool lockHere = EvolveComfirmCanvas == null || !EvolveComfirmCanvas.gameObject.activeInHierarchy;
        if (lockHere) SetPageInProgress(true);
        for (int i = 0; i < TireUp_consumeItems.Length; i++) 
        {
            int ca=RewardingSystem.GetAmount(TireUp_consumeItems[i]);
            if (TireUp_consumeAmount[i] > ca)
            {
                Debug.LogWarning("Not enouth evolve items!");
                if (lockHere) SetPageInProgress(false);
                return;
            }
        }
        for (int i = 0; i < TireUp_consumeItems.Length; i++) RewardingSystem.ConsumeItem(TireUp_consumeItems[i], TireUp_consumeAmount[i]);
        CharacterUpgradeSave.UnlockCharacterTire($"{rality}{current_code}", current_tire + 1);
        //ShowCertainCharacter(current_code);
        //
        Char_Rarity_Btns[current_tire].GetComponent<Button>().interactable=true;
        Char_Rarity_Btns[current_tire].transform.GetChild(0).gameObject.SetActive(false);
        //
        Destroy(current_display_character);
        ShowCertainCharInTire(current_tire + 1);
        PlatformAudio.PlaySfx(GetComponent<AudioSource>());
        if (lockHere) SetPageInProgress(false);
    }
    protected bool CheckTireUpAvailable(string code4)
    {
        if (current_tire == 3) return false;
        CharacterUpgradeSave.UpgradeDetails CUD = CharacterUpgradeSave.GetDetails(code4);
        if (CUD == null) { Debug.LogWarning("Insufficient CUD."); return false; }
        int upgradedLevel = CUD.upgraded_level;
        if (upgradedLevel < 10) return false;
        if (!CUD.tire_unlocked[current_tire]) { Debug.Log("Current Tire not unlocked."); return false; }
        if (CUD.tire_unlocked[current_tire + 1]) { Debug.Log("Next Tire already unlocked."); return false; }
        if (current_tire == 1 && upgradedLevel < 30) { Debug.Log("Tire Not enough level."); return false; }
        if (current_tire == 2 && upgradedLevel < 60) return false;
        //
        TotalUpgradeCost TUC = BundledAddressables.LoadSync<TotalUpgradeCost>($"Units/Cat Units/{code4[0]}/{code4.Substring(1, 3)}/upgrade");
        if (TUC == null) return false;
        if (current_tire >= TUC.cost.Length) return false;
        TireUp_consumeItems = new RewardName[TUC.cost[current_tire].upgrade_consume.Length];
        TireUp_consumeAmount = new int[TireUp_consumeItems.Length];
        for (int i = 0; i < TireUp_consumeItems.Length; i++)
        {
            TireUp_consumeItems[i] = TUC.cost[current_tire].upgrade_consume[i].reward_name;
            TireUp_consumeAmount[i] = TUC.cost[current_tire].upgrade_consume[i].count;
        }
        UpgradeMethod um = TUC.cost[current_tire].method;
        switch (um)
        {
            case UpgradeMethod.unavailable: return false;
            case UpgradeMethod.none: return true; 
            case UpgradeMethod.clearStage:
                if (PlayerPrefs.HasKey(string.Format(UXPref.TIREUPUNLOCKMARK, code4))) return true;
                else return false;
            case UpgradeMethod.clearStageAndItems:
                if (PlayerPrefs.HasKey(string.Format(UXPref.TIREUPUNLOCKMARK, code4)))return true;
                else return false;
            case UpgradeMethod.drawCards:return false;
            case UpgradeMethod.items: return true;
            default: return false;
        }
    }
    private void BackToBase()
    {
        if (returnToEquipMode && FrameUI != null)
        {
            FrameUI.ReturnToPrevious(FrameUIDisplayer.DoorAction.None);
            return;
        }
        baseCanvas.SubBacktoBase();
    }

    public void SetReturnToEquipMode(bool enabled)
    {
        returnToEquipMode = enabled;
    }
    #endregion

    #region Legend Ticket Exchange
    /// <summary>
    /// 传说票直接兑换（只在 Uber Rare 页出现）：第一次点亮出 "Confirm?"，第二次才真正扣票。
    /// 获得方式和抽卡完全一致——CharacterUpgradeSave.UpgradeCharacterByDraw，
    /// 它 plus_level++ 之后会顺手 UnlockCharacterTire(id, 0)，所以未解锁的角色一次到位。
    /// </summary>
    private void OnLegendExchangeClicked()
    {
        if (isLoadingRarityCharacters) return;
        if (!LegendExchangeUsable(out string id)) { RefreshLegendExchangeButton(); return; }

        if (!legendExchangeArmed)
        {
            legendExchangeArmed = true;
            ApplyLegendExchangeState();
            return;
        }

        // ConsumeItem 自带余量检查，扣不动就当无事发生（保底，正常走不到）
        if (!RewardingSystem.ConsumeItem(LegendExchangeTicket, LegendExchangeCost))
        {
            RefreshLegendExchangeButton();
            return;
        }

        CharacterUpgradeSave.UpgradeCharacterByDraw(id);
        // 刚解锁的角色要把列表里的锁图标去掉。解锁状态现在直接问 CharacterUpgradeSave
        // （存档层已有内存缓存），不再自建一份容易读脏的副本。
        if (virtualListReady && headIconGrid != null) headIconGrid.RebindVisible();

        baseCanvas.UpdateCurrencies();
        if (FrameUI != null) FrameUI.RefreshCurrencyAmounts();
        PlatformAudio.PlaySfx(GetComponent<AudioSource>());

        // ShowCertainCharacter 负责刷新阶段按钮上的锁和 upgradeLock（刚解锁的角色要解开升级按钮），
        // 随后 ShowCertainCharInTire 不重播动画，只更新数值面板，并回头把本按钮刷成新状态。
        ShowCertainCharacter(rality, current_code);
        ShowCertainCharInTire(current_tire, false);
    }

    /// <summary>清掉二次确认并重算显隐/文字。换角色、换阶段、换稀有度时都会走到。</summary>
    private void RefreshLegendExchangeButton()
    {
        legendExchangeArmed = false;
        ApplyLegendExchangeState();
    }

    private void ApplyLegendExchangeState()
    {
        if (LegendExchange_btn == null) return;

        bool show = !isLoadingRarityCharacters && LegendExchangeVisible();
        LegendExchange_btn.gameObject.SetActive(show);
        if (!show) return;

        string id = $"{rality}{current_code}";
        bool unlocked = CharacterUpgradeSave.GetDetails(id).tire_unlocked[0];
        // plus_level 已满：按钮照常显示，只是不给点，文字换成 MAX
        bool available = CharacterUpgradeSave.DrawUpgradeAvailable(id);

        LegendExchange_btn.interactable = available;
        // 二次确认的文字分两种：没解锁过是「确认解锁？」，已解锁是「确认 +1？」。
        // 未解锁的角色 plus_level 必然是 0，而上限至少是 10，所以 MAX 只会出现在已解锁的角色身上。
        SetLegendExchangeLabel(
            !available ? LegendExchangeMaxLabel
            : legendExchangeArmed ? (unlocked ? legendExchangePlusOneText : legendExchangeUnlockText)
            : legendExchangeRedeemText);
    }

    /// <summary>显隐条件：Uber Rare 页 + 至少有一张票 + 当前选中的角色确实属于这一页。</summary>
    private bool LegendExchangeVisible()
    {
        if (rality != LegendExchangeRarity) return false;
        if (RewardingSystem.GetAmount(LegendExchangeTicket) < LegendExchangeCost) return false;
        // current_code 还停在上一个稀有度时不能继续往下查：
        // CharacterUpgradeSave.GetDetails 碰到不存在的 id 会直接建一条，污染内存里的存档表。
        return CurrentCharacterInList();
    }

    private bool CurrentCharacterInList()
    {
        for (int i = 0; i < currentListEntries.Count; i++)
        {
            var e = currentListEntries[i];
            if (e != null && e.rarity == rality && string.Equals(e.code, current_code, System.StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private bool LegendExchangeUsable(out string id)
    {
        id = $"{rality}{current_code}";
        return LegendExchangeVisible() && CharacterUpgradeSave.DrawUpgradeAvailable(id);
    }

    private void SetLegendExchangeLabel(string text)
    {
        if (LegendExchange_text != null) LegendExchange_text.text = text;
    }

    /// <summary>
    /// 三段文字都是异步取的，回来一个就重刷一次按钮（只改文字，不动二次确认状态）。
    /// 表里没这条 id 时 LocalizationHelper 回 null，退回显示 id 本身，不报错。
    /// </summary>
    private void CacheLegendExchangeTexts()
    {
        LocalizationHelper.GetLocalizedText(UXPref.Localized_UI, LegendExchangeRedeemTextId, localized =>
        {
            if (this == null) return;
            legendExchangeRedeemText = localized ?? LegendExchangeRedeemTextId;
            ApplyLegendExchangeState();
        });
        LocalizationHelper.GetLocalizedText(UXPref.Localized_UI, LegendExchangeUnlockTextId, localized =>
        {
            if (this == null) return;
            legendExchangeUnlockText = localized ?? LegendExchangeUnlockTextId;
            ApplyLegendExchangeState();
        });
        LocalizationHelper.GetLocalizedText(UXPref.Localized_UI, LegendExchangePlusOneTextId, localized =>
        {
            if (this == null) return;
            legendExchangePlusOneText = localized ?? LegendExchangePlusOneTextId;
            ApplyLegendExchangeState();
        });
    }
    #endregion

    protected override void OnDestroy()
    {
        if (loadRarityRoutine != null) StopCoroutine(loadRarityRoutine);
        if (showCharacterRoutine != null) StopCoroutine(showCharacterRoutine);
        if (showTireRoutine != null) StopCoroutine(showTireRoutine);
        Destroy(current_display_character);
        if (headIconGrid != null) headIconGrid.Dispose();
        base.OnDestroy();
    }

    public void ShowChangeBGPage()
    {
        Transform t=Instantiate(Resources.Load<GameObject>("UI/ChangeBackgroundPage")).transform;
        t.SetParent(gameObject.transform,false);
        t.localScale = Vector3.one;
        if (current_display_character != null) Destroy(current_display_character);
    }
    public void UpdateBackground()
    {
        if (backgroundSwitcher != null) backgroundSwitcher.ApplyCurrentBackgroundImmediate();
        else StartCoroutine(UpdateBackgroundRoutine());
    }

    private IEnumerator UpdateBackgroundRoutine()
    {
        int bgn = PlayerPrefs.GetInt(UXPref.Localized_BGnum, 0);
        string address = $"Background/Maps/{bgn}";
        var list = new BundledAddressables.PrewarmList();
        list.Add<Sprite>(address);
        yield return BundledAddressables.PrewarmRoutine(list);
        if (background != null) background.sprite = BundledAddressables.LoadSync<Sprite>(address);
    }

    private void ShowProfTable()
    {
        Instantiate(ProficiencyTable).GetComponent<ProficientTable>().Initialize(current_prof);
    }

    /// <summary>
    /// 把当前展示的立绘重建一遍。立绘是 Instantiate 到场景根的，不跟着 Canvas 走，
    /// 所以凡是为了避让其它面板把它销毁掉的地方，都要在面板关闭后调这个。
    /// </summary>
    public void RefreshDisplayCharacter()
    {
        if (isLoadingRarityCharacters || string.IsNullOrEmpty(current_code)) return;
        ShowCertainCharInTire(current_tire, true);
    }

    /// <summary>
    /// 页面进入。首次打开由 Start 负责初始化，这里只开门；
    /// 从编队页返回时负责把被 OnExit 销毁的立绘重建回来。
    /// </summary>
    public override IEnumerator OnEnter()
    {
        // 必须在第一个 yield 之前读并置位：首次打开时 OnEnter 先跑了一步再轮到 Start。
        bool isReturning = hasEnteredOnce;
        hasEnteredOnce = true;

        if (FrameUI != null)
        {
            FrameUI.OpenDoor();
            yield return new WaitForSecondsRealtime(FrameUIAnimations.DoorDuration);
        }

        // 编队页改不了角色的解锁/等级，所以列表和数值面板都不用重建，
        // 只要把立绘召回来。resetAnimation: true 就是重建立绘的那条路。
        if (!isReturning) yield break;

        if (isLoadingRarityCharacters)
        {
            // Unity 在 SetActive(false) 时会杀掉协程。如果上次是在分帧铺列表的中途
            // 被「打开编队页」打断的，isLoadingRarityCharacters 会永远停在 true，
            // 而它是 ShowCertainCharacter / ShowCertainCharInTire / ReloadFilteredCharacters
            // 的总闸，整页就彻底点不动了。这里负责把它救回来。
            SetRarityLoadingState(false);
            loadRarityRoutine = null;
            ReloadFilteredCharacters(false);
            yield break;
        }

        if (!string.IsNullOrEmpty(current_code))
        {
            RefreshDisplayCharacter();
        }
    }

    public override IEnumerator OnExit()
    {
        // 立绘是 Instantiate 到场景根的，不跟着 Canvas 一起隐藏。
        // 以前这里不管它，所以「图鉴 → 编队」时图鉴这只猫会留在场景里，
        // 和编队页自己召的那只叠在一起。
        if (current_display_character != null)
        {
            Destroy(current_display_character);
            current_display_character = null;
        }
        if (FrameUI != null)
        {
            FrameUI.CloseDoor();
            yield return new WaitForSecondsRealtime(FrameUIAnimations.DoorDuration);
        }
    }

    private void InitializeVirtualizedHeadIconList()
    {
        if (HeadIcon_ScrollingArea == null || CatHeadIcon == null) return;

        if (HeadIconScrollRect == null) HeadIconScrollRect = HeadIcon_ScrollingArea.GetComponentInParent<ScrollRect>();
        if (HeadIconScrollRect == null) return;

        var grid = HeadIcon_ScrollingArea.GetComponent<GridLayoutGroup>();
        if (grid != null) grid.enabled = false;
        var vertical = HeadIcon_ScrollingArea.GetComponent<VerticalLayoutGroup>();
        if (vertical != null) vertical.enabled = false;
        var fitter = HeadIcon_ScrollingArea.GetComponent<ContentSizeFitter>();
        if (fitter != null) fitter.enabled = false;

        if (iconStepY <= 1f)
        {
            var iconRect = CatHeadIcon.GetComponent<RectTransform>();
            iconStepY = iconRect != null ? Mathf.Max(1f, iconRect.sizeDelta.y) : 200f;
        }

        float iconWidth = iconStepX;
        var itemRect = CatHeadIcon.GetComponent<RectTransform>();
        if (iconWidth <= 1f && itemRect != null) iconWidth = itemRect.sizeDelta.x;
        iconWidth = Mathf.Max(1f, iconWidth);

        headIconGrid = new VirtualizedScrollGrid<UnitFilterIndexAsset.CatEntry>(
            new VirtualizedScrollGrid<UnitFilterIndexAsset.CatEntry>.Settings
            {
                Content = HeadIcon_ScrollingArea,
                ScrollRect = HeadIconScrollRect,
                ItemPrefab = CatHeadIcon,
                Columns = Mathf.Max(1, headIconColumns),
                CellWidth = iconWidth,
                CellHeight = iconStepY,
                PreloadRows = Mathf.Max(0, preloadRows),
                DisableAutoLayout = true
            },
            BindHeadIconData
        );
        headIconGrid.Initialize();

        virtualListReady = true;
    }

    private static string GetDeployIconAddress(int rarity, string code, int tire)
        => $"Units/Cat Units/{rarity}/{code}/{tire}/icon_deploy";

    private void BindHeadIconData(GameObject iconGO, int _, UnitFilterIndexAsset.CatEntry entry)
    {
        if (iconGO == null || entry == null) return;
        var icb = iconGO.GetComponent<IndexCatButton>();
        if (icb == null) return;

        icb.SetCharacterCode(entry.rarity, entry.code);
        icb.CIC = this;
        AsyncIconLoader.Instance.Load(iconGO, GetDeployIconAddress(entry.rarity, entry.code, 0),
            sprite => { if (icb != null) icb.SetCatHead(sprite); });
        icb.SetUnlocked(CharacterUpgradeSave.GetDetails(entry.SaveId).tire_unlocked[0]);
    }

    #region Talent Operation
    /// <summary>
    /// 本能按钮什么时候能点：开了三阶 + upgrade 资源里勾了 talent_available + 做了 talent 资源 + 还没解锁过。
    /// 等级和物品够不够一律不在这里拦——那是 TalentUnlockBoard 里标红 + 禁用解锁按钮的事，
    /// 本按钮只负责「这角色有没有本能这条路可走、还没走完」。
    /// </summary>
    private bool TalentUnlockAvailable(CharacterUpgradeSave.UpgradeDetails ud)
    {
        if (ud == null) return false;
        if (ud.tire_unlocked == null || ud.tire_unlocked.Length < 3 || !ud.tire_unlocked[2]) return false;
        if (ud.talent_unlocked) return false;
        if (currentUpgradeCost == null || !currentUpgradeCost.talent_available) return false;
        return TalentData.Exists($"{rality}{current_code}");
    }

    private void OnTalentClicked()
    {
        // 面板是独占的：已经开着就别再叠一层
        if (talentBoard != null) return;
        GameObject prefab = TalentUnlockBoardPrefab != null
            ? TalentUnlockBoardPrefab
            : Resources.Load<GameObject>(TalentUnlockBoardPath);
        if (prefab == null)
        {
            Debug.LogError($"[CatIndexCanvas] Missing talent unlock board prefab at Resources/{TalentUnlockBoardPath}");
            return;
        }

        GameObject go = Instantiate(prefab);
        go.transform.SetParent(transform, false);
        go.transform.localScale = Vector3.one;
        talentBoard = go.GetComponent<TalentUnlockBoard>();
        if (talentBoard == null)
        {
            Debug.LogError("[CatIndexCanvas] Talent unlock board prefab has no TalentUnlockBoard component.");
            Destroy(go);
            return;
        }
        // SetPageInProgress 的加解锁由面板自己管（它销毁时会解锁），这里只管传上下文
        talentBoard.Initialize(rality, current_code, this, OnTalentUnlockedFromBoard);
    }

    /// <summary>面板里真正解锁成功后的回调：刷货币条 + 让图鉴立刻显示叠加后的本能效果。</summary>
    private void OnTalentUnlockedFromBoard()
    {
        baseCanvas.UpdateCurrencies();
        if (FrameUI != null) FrameUI.RefreshCurrencyAmounts();
        // 不重播动画，只更新数值面板与按钮状态（本能按钮会在这里变灰）
        ShowCertainCharInTire(current_tire, false);
        PlatformAudio.PlaySfx(GetComponent<AudioSource>());
    }
    #endregion

    private void InitializeBackgroundSwitcher()
    {
        backgroundSwitcher = GetComponent<CatBackgroundSwitcher>();
        if (backgroundSwitcher == null) backgroundSwitcher = gameObject.AddComponent<CatBackgroundSwitcher>();
        backgroundSwitcher.Initialize(background, ghostMaterialTemplate, null);
    }

    private void RefreshUpgradeButtonsVisual()
    {
        if (Upgrade_btn != null)
        {
            Upgrade_btn.SetFrameColorPersistent(Upgrade_btn.interactable ? UpgradeButtonEnabledColor : UpgradeButtonDisabledColor);
        }
        if (TireUp_btn != null)
        {
            TireUp_btn.SetFrameColorPersistent(TireUp_btn.interactable ? UpgradeButtonEnabledColor : UpgradeButtonDisabledColor);
        }
        if (Talent_btn != null)
        {
            Talent_btn.SetFrameColorPersistent(Talent_btn.interactable ? UpgradeButtonEnabledColor : UpgradeButtonDisabledColor);
        }
    }

    private RewardName GetCateyeConsumeReward(int rarity)
    {
        if (CateyeConsume_rality.TryGetValue(rarity, out RewardName reward))
        {
            return reward;
        }
        return RewardName.Cateye_EX;
    }

    private int GetCateyeConsumeAmount(int rarity, int upgradedLevel)
    {
        if (rarity <= 0 || upgradedLevel < 30) return 0;
        if (upgradedLevel < 40) return 1;
        if (upgradedLevel < 50) return 2;
        return 5;
    }

    private void RefreshFrameUICurrenciesForRarity()
    {
        cateyeConsuming = GetCateyeConsumeReward(rality);
        runtimeExtraCurrencyIds.Clear();

        if (ExtraCurrencyIds != null)
        {
            for (int i = 0; i < ExtraCurrencyIds.Count; i++)
            {
                int id = ExtraCurrencyIds[i];
                if (!runtimeExtraCurrencyIds.Contains(id)) runtimeExtraCurrencyIds.Add(id);
            }
        }

        int catEyeRewardId = RewardingSystem.RewardNumMap[cateyeConsuming];
        if (!runtimeExtraCurrencyIds.Contains(catEyeRewardId)) runtimeExtraCurrencyIds.Add(catEyeRewardId);

        // Uber Rare 页多挂一个传说票，和直接兑换按钮对应。这里不看票数，
        // 免得刚好花完最后一张时货币条当场少一格。
        if (rality == LegendExchangeRarity)
        {
            int legendTicketId = RewardingSystem.RewardNumMap[LegendExchangeTicket];
            if (!runtimeExtraCurrencyIds.Contains(legendTicketId)) runtimeExtraCurrencyIds.Add(legendTicketId);
        }

        // 这个方法现在跟着「换展示角色」走，而换角色很容易连点。
        // FrameUI.SetCurrentExtraCurrencies 会重建货币条的子物体，所以 id 列表没变就别叫。
        if (CurrencyIdsUnchanged()) return;

        lastPushedCurrencyIds.Clear();
        lastPushedCurrencyIds.AddRange(runtimeExtraCurrencyIds);
        if (FrameUI != null) FrameUI.SetCurrentExtraCurrencies(runtimeExtraCurrencyIds);
    }

    private bool CurrencyIdsUnchanged()
    {
        if (lastPushedCurrencyIds.Count != runtimeExtraCurrencyIds.Count) return false;
        for (int i = 0; i < runtimeExtraCurrencyIds.Count; i++)
        {
            if (lastPushedCurrencyIds[i] != runtimeExtraCurrencyIds[i]) return false;
        }
        return true;
    }
    private void InfoBoardDisplay()=>character_info_board.SetActive(!character_info_board.activeSelf);
}
