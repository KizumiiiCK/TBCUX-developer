using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class EquipCanvas : UICanvasMain
{
    private struct EquipListEntry
    {
        /// <summary>索引里的条目，带 rarity / code / 每阶是否存在。</summary>
        public UnitFilterIndexAsset.CatEntry Source;

        /// <summary>存档已解锁 ∩ 该阶在资源里确实存在。</summary>
        public bool[] Unlocked;

        public string Code => Source.code;
        public int Rality => Source.rarity;
        public string SaveId => Source.SaveId;
    }

    /// <summary>
    /// 一个角色四个阶的展示数据。EquipCatSetController 支持就地切阶，
    /// 所以必须一次性把四阶的图和耗费都给它，没办法只给当前阶。
    /// 但这份数据是在「绑定到屏幕上」时才凑的，没滚到的角色一字节不读。
    /// </summary>
    private sealed class TierVisuals
    {
        public Sprite[] Icons;
        public int[] Costs;
    }

    private GameObject mainCamera;
    public int team_num = 0;
    private string[] char_codes = new string[13];
    /// <summary>
    /// 打开过滤面板。EquipCanvas 原先没有这个按钮，需要在预制体上新加一个。
    /// 留空也能跑——只是玩家改不了过滤条件，列表恒为默认（稀有度 0 里已拥有的）。
    /// </summary>
    [SerializeField] private Button Filter_btn;
    [SerializeField] private Button GoToCatIndex_btn;
    [SerializeField] private EquipTeamSelectionPanel teamSelectionPanel;
    [SerializeField] private Image background;
    [SerializeField] private ShowEnemyBoard SEB;
    [SerializeField] private LevelRestrictionBoard levelRestrictionBoard;
    [Header("Instantiators")]
    [SerializeField] private RectTransform HeadIcon_ScrollingArea;
    [SerializeField] private ScrollRect headIconScrollRect;
    [SerializeField] private GameObject EquipHeadIcon;
    [SerializeField] private int headIconColumns = 1;
    [SerializeField] private float headIconCellWidth = 270f;
    [SerializeField] private float headIconCellHeight = 200f;
    [SerializeField] private int headIconPreloadRows = 2;
    [Tooltip("分帧绑定时每帧最多新绑几个条目。调小更顺但铺满更慢。")]
    [SerializeField] private int headIconBindPerFrame = 6;
    //[SerializeField] private CustomScrollbar scrollbar_setting;
    [Header("Main Controllers")]
    private int current_modifying_slot = 0;
    private string currentTeamName;
    private GameObject current_display_character;
    private string[] currentRestrictions;
    private LevelRestrictionHelper.RestrictionRules activeRestrictionRules;
    private readonly List<EquipListEntry> equipListEntries = new List<EquipListEntry>();
    /// <summary>过滤结果的中转缓冲。复用同一个 List，免得每次换条件都产生垃圾。</summary>
    private readonly List<UnitFilterIndexAsset.CatEntry> filterMatchedCats =
        new List<UnitFilterIndexAsset.CatEntry>();
    private readonly Dictionary<string, int> displayTireByCharacter = new Dictionary<string, int>();

    /// <summary>按角色缓存的四阶图 + 耗费，第一次绑定到屏幕上时才凑。</summary>
    private readonly Dictionary<string, TierVisuals> tierVisualsCache = new Dictionary<string, TierVisuals>();

    private VirtualizedScrollGrid<EquipListEntry> headIconGrid;
    private bool isLoadingRarityCharacters = false;
    private Coroutine loadRarityRoutine;
    private Coroutine showCharacterRoutine;

    /// <summary>
    /// OnEnter 在「首次打开」和「从子页面返回」两种时机都会调，得自己区分。
    /// 标记在 OnEnter 开头、所有 yield 之前置位，这样就不依赖它和 Start 的先后顺序。
    /// </summary>
    private bool hasEnteredOnce = false;

    /// <summary>
    /// 当前稀有度下「谁解锁了哪几阶」的指纹。从图鉴返回时拿它和现状比一下，
    /// 一样就什么都不做，避免白白重建列表。
    /// </summary>
    private int lastListSignature;

    /// <summary>上一次展示的立绘，返回页面时用它原样恢复。</summary>
    private string lastShownUnit;

    private const string CatIndexCanvasPrefab = "UpgradeCanvas";

    // Start is called before the first frame update
    void Start()
    {
        mainCamera = GameObject.Find("Main Camera");
        GetComponent<Canvas>().worldCamera=mainCamera.GetComponent<Camera>();
        InitializeButtons();
        InitializeHeadIconGrid();
        UpdateBackground();
        ReloadFilteredCharacters();
        team_num = PlayerPrefs.GetInt(SelectionsSave.pref_teamnum, 0);
        char_codes = SelectionsSave.GetRow(team_num);
        BuildDisplayTireCacheFromTeam();
        currentTeamName = TeamNameSave.GetTeamNameOrDefault(team_num);
        teamSelectionPanel?.SetTeamDisplay(team_num, currentTeamName);
        ShowSelectionList();
        MarkCharacters();
        ApplyRestrictionContext(currentRestrictions);
        ShowFirstSlotCharacter();
    }
    private void OnDisable()
    {
        if(current_display_character != null)
        {
            Destroy(current_display_character);
            current_display_character = null;
        }
    }
    // Update is called once per frame
    //void Update()
    //{

    //}
    public void ReloadFilteredCharacters(bool resetScrollPosition = true)
    {
        if (isLoadingRarityCharacters) return;
        if (loadRarityRoutine != null) StopCoroutine(loadRarityRoutine);
        loadRarityRoutine = StartCoroutine(ReloadFilteredCharactersRoutine(resetScrollPosition));
    }

    private IEnumerator ReloadFilteredCharactersRoutine(bool resetScrollPosition)
    {
        isLoadingRarityCharacters = true;
        if (headIconScrollRect != null) headIconScrollRect.enabled = false;

        displayTireByCharacter.Clear();
        BuildDisplayTireCacheFromTeam();
        // 和 equipListEntries 同生同死：两者都是按当时的 tire_unlocked 算出来的，
        // 只清一个会让新解锁的阶拿到空图。
        tierVisualsCache.Clear();

        // 第一次进页读一次索引资源（几毫秒），之后恒为空操作。
        yield return UnitFilterIndex.EnsureBuilt();

        // requireOwned: 编队页恒为「只看已获得」——没拥有的猫根本上不了场。
        // 这个硬条件不写回共享条件，否则回到猫图鉴会发现「只看已获得」莫名被打开了。
        CharacterFilterQuery.CollectCats(CharacterFilterSession.Cat, filterMatchedCats, requireOwned: true);

        equipListEntries.Clear();
        for (int i = 0; i < filterMatchedCats.Count; i++)
        {
            var source = filterMatchedCats[i];
            bool[] saveUnlocked = CharacterUpgradeSave.GetDetails(source.SaveId).tire_unlocked;
            if (saveUnlocked == null || saveUnlocked.Length < 4) continue;

            var unlocked = new bool[4];
            for (int t = 0; t < 4; t++)
            {
                // 存档说解锁了还不够，资源里这一阶也得真的存在。
                unlocked[t] = saveUnlocked[t]
                              && source.tierExists != null
                              && t < source.tierExists.Length
                              && source.tierExists[t];
            }

            equipListEntries.Add(new EquipListEntry { Source = source, Unlocked = unlocked });
        }

        var costPrewarm = new BundledAddressables.PrewarmList();
        for (int i = 0; i < equipListEntries.Count; i++)
        {
            var entry = equipListEntries[i];
            for (int t = 0; t < 4; t++)
            {
                if (entry.Unlocked == null || t >= entry.Unlocked.Length || !entry.Unlocked[t]) continue;
                costPrewarm.Add<CharacterData>($"Units/Cat Units/{entry.Rality}/{entry.Code}/{t}/data");
            }
        }
        yield return BundledAddressables.PrewarmRoutine(costPrewarm);

        if (headIconGrid != null)
        {
            yield return headIconGrid.SetDataStaggered(
                equipListEntries, headIconBindPerFrame, resetScrollPosition);
        }

        lastListSignature = ComputeListSignature();
        loadRarityRoutine = null;
        isLoadingRarityCharacters = false;
        if (headIconScrollRect != null) headIconScrollRect.enabled = true;
        MarkCharacters();
    }
    public void InitializeButtons()
    {
        if (teamSelectionPanel == null) teamSelectionPanel = GetComponentInChildren<EquipTeamSelectionPanel>(true);
        if (teamSelectionPanel != null)
        {
            teamSelectionPanel.Initialize(
                InTeamButtonOnClick,
                SwitchPositionOnClick,
                RemoveChosenCharacter,
                ChangeTeam,
                OnTeamNameChanged
            );
        }
        if (GoToCatIndex_btn != null) GoToCatIndex_btn.onClick.AddListener(OpenCatIndexFromEquip);
        if (Filter_btn != null) Filter_btn.onClick.AddListener(OpenCharacterFilter);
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
                // 编队页恒为「只看已获得」：Toggle 显示成开且禁用。
                AllowUnlockedToggle = false,
                UseEnemySubTraitIcons = false,
                TotalCount = UnitFilterIndex.Cats.Count,
                HitCounter = c => CharacterFilterQuery.CountCats(c, requireOwned: true),
            },
            confirmed =>
            {
                CharacterFilterSession.Cat.CopyFrom(confirmed);
                ReloadFilteredCharacters();
            });
    }
    private void OpenCatIndexFromEquip()
    {
        if (FrameUI == null) return;
        FrameUI.OpenPage(
            CatIndexCanvasPrefab,
            page =>
            {
                var catIndex = page != null ? page.GetComponent<CatIndexCanvas>() : null;
                if (catIndex != null) catIndex.SetReturnToEquipMode(true);
            },
            null,
            FrameUIDisplayer.DoorAction.None
        );
    }
    private void ShowSelectionList()
    {
        if (teamSelectionPanel != null) teamSelectionPanel.RefreshSlots(char_codes);
    }
    private void ShowFirstSlotCharacter()
    {
        if (char_codes == null || char_codes.Length == 0) return;
        if (!CharacterPlacer.TryParse(char_codes[0], true, out UnitIdentity identity) || !identity.IsValid) return;
        if (!identity.AssetIsCat || identity.CharacterCode.Length < 5) return;
        ShowCertainCharacter(identity.CharacterCode[0] - '0', identity.CharacterCode.Substring(1, 3), identity.CharacterCode[4] - '0');
    }
    private void MarkCharacters(bool selecting=true)
    {
        MarkSelectedCharacter(null, selecting);
    }
    public void AddCharacterOrSwitchTire(int rality, string code, int tire)
    {
        string cc = rality.ToString() + code;
        string fullcc = cc + tire.ToString();
        if (LevelRestrictionHelper.TryAssignMatchingForcedSlots(activeRestrictionRules, cc, char_codes))
        {
            for (int i = 0; i < LevelRestrictionHelper.ForcedSlotCount; i++)
            {
                if (!LevelRestrictionHelper.ForcedSlotMatchesUnit(activeRestrictionRules, i, cc)) continue;
                teamSelectionPanel?.PlaySlotChangeFeedback(i);
            }
            ShowSelectionList();
            SaveCurrentTeamState();
            MarkSelectedCharacter($"{rality}{code}{tire}");
            ShowCertainCharacter(rality, code, tire);
            return;
        }

        int upperbound = 10;
        int lowerbound = 0;
        if (rality == 6) { upperbound = 13; lowerbound = 10; }

        bool has_empty_slot = false;
        for (int i = lowerbound; i < upperbound; i++)
        {
            if (LevelRestrictionHelper.IsSlotForced(activeRestrictionRules, i)) continue;
            if (char_codes[i] == string.Empty || char_codes[i] == null) {has_empty_slot = true; continue; }
            if (char_codes[i].Substring(0, 4) == cc)
            {
                Debug.Log($"Matched at pos {i}");
                char_codes[i] = fullcc;
                ShowSelectionList();
                SaveCurrentTeamState();
                MarkSelectedCharacter($"{rality}{code}{tire}");
                ShowCertainCharacter(rality, code, tire);
                teamSelectionPanel?.PlaySlotChangeFeedback(i);
                return;
            }
        }
        if (has_empty_slot)
        {
            for(int i = lowerbound; i < upperbound; i++)
            {
                if (LevelRestrictionHelper.IsSlotForced(activeRestrictionRules, i)) continue;
                if(char_codes[i] == string.Empty || char_codes[i] == null) 
                { 
                    char_codes[i] = fullcc;
                    ShowSelectionList();
                    SaveCurrentTeamState();
                    MarkSelectedCharacter($"{rality}{code}{tire}");
                    ShowCertainCharacter(rality, code, tire);
                    teamSelectionPanel?.PlaySlotChangeFeedback(i);
                    break;
                }
            }
        }
        else
        {

        }
    }
    private void InTeamButtonOnClick(int position)
    {
        if (char_codes[position] == string.Empty || char_codes[position] == null) return;
        current_modifying_slot = position;
        teamSelectionPanel?.ShowSwapPanel(position);
    }
    private void SwitchPositionOnClick(int position)
    {
        teamSelectionPanel?.HideSwapPanel();
        if (current_modifying_slot == position) return;
        if (current_modifying_slot >= 10) return;

        string destination_code = char_codes[position];
        char_codes[position] = char_codes[current_modifying_slot];
        char_codes[current_modifying_slot] = destination_code;
        SaveCurrentTeamState();
        ShowSelectionList();
        teamSelectionPanel?.PlaySlotChangeFeedback(current_modifying_slot);
        teamSelectionPanel?.PlaySlotChangeFeedback(position);
    }
    private void RemoveChosenCharacter()
    {
        teamSelectionPanel?.HideSwapPanel();
        char_codes[current_modifying_slot] = string.Empty;
        SaveCurrentTeamState();
        ShowSelectionList();
        MarkCharacters();
    }
    /// <summary>
    /// 刷新头像上的选中框。参数留着是因为调用点很多，但实际不需要——
    /// 虚拟列表重绑可见项时会自己按队伍状态重算每个头像的选中态。
    /// </summary>
    public void MarkSelectedCharacter(string code, bool selecting = true)
    {
        headIconGrid?.RebindVisible();
    }
    private void ChangeTeam(bool after)
    {
        SaveCurrentTeamState();
        int addon=after ? 1 : -1;
        team_num = (team_num + addon) % 10;
        if (team_num == -1) team_num = 9;
        PlayerPrefs.SetInt(SelectionsSave.pref_teamnum, team_num);
        char_codes = SelectionsSave.GetRow(team_num);
        BuildDisplayTireCacheFromTeam();
        currentTeamName = TeamNameSave.GetTeamNameOrDefault(team_num);
        teamSelectionPanel?.SetTeamDisplay(team_num, currentTeamName);
        ShowSelectionList();
        MarkCharacters();
        ShowFirstSlotCharacter();
    }

    private void OnTeamNameChanged(string inputName)
    {
        currentTeamName = TeamNameSave.NormalizeTeamName(team_num, inputName);
        SaveCurrentTeamState();
    }

    private void SaveCurrentTeamState()
    {
        SelectionsSave.SetRow(team_num, char_codes);
        TeamNameSave.SetTeamName(team_num, currentTeamName);
    }
    public void ShowCertainCharacter(int r, string code, int tire)
    {
        if (showCharacterRoutine != null) StopCoroutine(showCharacterRoutine);
        showCharacterRoutine = StartCoroutine(ShowCertainCharacterRoutine(r, code, tire));
    }

    private IEnumerator ShowCertainCharacterRoutine(int r, string code, int tire)
    {
        string unitCode = $"{r}{code}{tire}";
        string loadPath = $"Units/Cat Units/{r}/{code}/{tire}/";

        var list = new BundledAddressables.PrewarmList();
        BattlePrewarm.AddUnit(list, true, unitCode);
        list.Add<GameObject>("Units/Cat Units/catunit");
        yield return BundledAddressables.PrewarmRoutine(list);

        CharacterData CD = BundledAddressables.LoadSync<CharacterData>(loadPath + "data");
        if (CD == null)
        {
            Debug.LogWarning($"[EquipCanvas] Missing character data at {loadPath}data");
            current_display_character = null;
            showCharacterRoutine = null;
            yield break;
        }

        Application.targetFrameRate = 30;
        if (current_display_character != null) DestroyImmediate(current_display_character.gameObject);
        lastShownUnit = unitCode;
        current_display_character = CharacterSummoner.CreateACharacter(true, lastShownUnit, true);
        if (current_display_character != null)
        {
            CharacterSummoner.SetCharacterPosition(current_display_character,
                mainCamera.transform.position + new Vector3(CD.UNITYAnimated ? -2 : 0, -4, 10));
            CharacterVisualLoader.ResetAnimationOrderLayer(current_display_character, "UI", 3);
            CharacterVisualLoader.SwitchAnimation(current_display_character, CD.UNITYAnimated, 2);
            current_display_character.transform.localScale *= 1.5f;
        }
        showCharacterRoutine = null;
    }
    public void ShowChangeBGPage()
    {
        Transform t = Instantiate(Resources.Load<GameObject>("UI/ChangeBackgroundPage")).transform;
        t.SetParent(gameObject.transform);
        t.position = Vector3.zero;
        t.localScale = Vector3.one;
    }
    public void UpdateBackground()
    {
        StartCoroutine(UpdateBackgroundRoutine());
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
    private void OnDestroy()
    {
        if (loadRarityRoutine != null) StopCoroutine(loadRarityRoutine);
        if (showCharacterRoutine != null) StopCoroutine(showCharacterRoutine);
        SaveCurrentTeamState();
        Destroy(current_display_character);
        if (headIconGrid != null) headIconGrid.Dispose();
    }
    public void ChanageSEBShowInfo(string[] enemyAppears, string[] restrictions = null, bool blindEnemyIcons = false)
    {
        currentRestrictions = restrictions;
        if (SEB != null) SEB.ShowEnemies(enemyAppears, null, blindEnemyIcons);
        ApplyRestrictionContext(restrictions);
    }

    private void ApplyRestrictionContext(string[] restrictions)
    {
        activeRestrictionRules = LevelRestrictionHelper.Parse(restrictions);
        teamSelectionPanel?.ApplyLevelRestrictions(activeRestrictionRules);

        if (levelRestrictionBoard == null) return;

        bool hasLines = restrictions != null && restrictions.Length > 0;
        levelRestrictionBoard.gameObject.SetActive(hasLines);
        if (hasLines) levelRestrictionBoard.ShowRestrictions(restrictions);
    }

    /// <summary>
    /// 页面进入。首次打开由 Start 负责初始化，这里只开门；
    /// 从子页面返回时负责把页面跟存档对齐。
    ///
    /// <para>
    /// FrameUIDisplayer.ReturnToPrevious 是把上一页的实例直接 SetActive(true) 复活的，
    /// Start 不会重跑。所以「编队 → 图鉴里进化或解锁了一只猫 → 返回编队」
    /// 以前看不到新角色 / 新阶，必须手动切一次稀有度才刷新。
    /// </para>
    /// </summary>
    public override IEnumerator OnEnter()
    {
        // 必须在第一个 yield 之前读并置位：首次打开时 OnEnter 先跑了一步再轮到 Start，
        // 谁在前谁在后不能靠猜。
        bool isReturning = hasEnteredOnce;
        hasEnteredOnce = true;

        if (FrameUI != null)
        {
            FrameUI.OpenDoor();
            yield return new WaitForSecondsRealtime(FrameUIAnimations.DoorDuration);
        }

        if (isReturning) yield return RefreshAfterReturn();
    }

    /// <summary>
    /// 从子页面返回后的对齐。两件事：列表跟存档对齐、立绘重建。
    /// </summary>
    private IEnumerator RefreshAfterReturn()
    {
        // Unity 在 SetActive(false) 时会杀掉协程。如果上次是在分帧铺列表的中途
        // 被「打开图鉴页」打断的，列表就停在铺了一半的状态，
        // 而 isLoadingRarityCharacters 还停在 true——之后所有 ReloadFilteredCharacters 都会被它挡掉。
        bool wasInterrupted = isLoadingRarityCharacters;
        if (wasInterrupted)
        {
            isLoadingRarityCharacters = false;
            loadRarityRoutine = null;
            if (headIconScrollRect != null) headIconScrollRect.enabled = true;
        }

        // 队伍在图鉴里改不了，但图鉴会改角色的解锁状态，所以得重算指纹。
        // 指纹不变就跳过：绝大多数返回都是什么都没改，没必要重建列表把滚动位置丢了。
        if (wasInterrupted || ComputeListSignature() != lastListSignature)
        {
            // 存档变了，按阶的图和耗费得重读。
            tierVisualsCache.Clear();
            if (loadRarityRoutine != null) StopCoroutine(loadRarityRoutine);
            // 被打断过就重置滚动位置（列表本来就没铺完）；
            // 正常返回则保留，玩家是从某个角色点进图鉴的，回来应该还在那里。
            loadRarityRoutine = StartCoroutine(
                ReloadFilteredCharactersRoutine(wasInterrupted));
            yield return loadRarityRoutine;
        }
        else
        {
            // 列表结构没变，但选中框和当前阶可能跟队伍不一致了，重绑一下就行。
            MarkCharacters();
        }

        // 立绘是 Instantiate 到场景根的，不跟着 Canvas 一起隐藏，
        // 所以 OnExit 里必须销毁它（否则会穿到子页面上），回来就得重建。
        RestoreDisplayCharacter();
    }

    /// <summary>
    /// 重建上一次展示的立绘。它已经不在队伍里了（在图鉴里被换掉等）也没关系，
    /// 立绘只是展示，和队伍没强约束。还没展示过任何角色时回落到第一个槽位。
    /// </summary>
    private void RestoreDisplayCharacter()
    {
        if (string.IsNullOrEmpty(lastShownUnit) || lastShownUnit.Length < 5)
        {
            ShowFirstSlotCharacter();
            return;
        }
        ShowCertainCharacter(lastShownUnit[0] - '0', lastShownUnit.Substring(1, 3), lastShownUnit[4] - '0');
    }

    /// <summary>
    /// 当前稀有度下「列表该长什么样」的指纹：哪些角色在列表里 + 各自解锁了哪几阶。
    ///
    /// <para>
    /// 注意这是哈希，理论上可能碰撑。碰撑的后果是这一次返回没刷列表（跟改动前
    /// 的行为一样），玩家切一次稀有度就好了；为此去存一份完整快照做逐项比对不值得。
    /// </para>
    /// </summary>
    private int ComputeListSignature()
    {
        // 种子带上过滤条件本身：条件变了列表内容必然变，但逐项哈希有可能碰巧相同。
        // 以前这里用的是 rality——混排之后「列表的稀有度」已经不存在了。
        int hash = 17 + CharacterFilterSession.Cat.ContentHash() * 31;

        CharacterFilterQuery.CollectCats(CharacterFilterSession.Cat, signatureBuffer, requireOwned: true);
        for (int i = 0; i < signatureBuffer.Count; i++)
        {
            var source = signatureBuffer[i];
            bool[] saveUnlocked = CharacterUpgradeSave.GetDetails(source.SaveId).tire_unlocked;
            if (saveUnlocked == null || saveUnlocked.Length < 4) continue;

            int tierBits = 0;
            for (int t = 0; t < 4; t++)
            {
                if (saveUnlocked[t]) tierBits |= 1 << t;
            }
            // 稀有度要进哈希：混排之后不同稀有度可能有相同的 code。
            unchecked { hash = hash * 31 + (source.rarity * 1000 + source.code.GetHashCode()) * 16 + tierBits; }
        }
        return hash;
    }

    /// <summary>算指纹用的缓冲。和 filterMatchedCats 分开，免得算指纹时把正在用的列表冲掉。</summary>
    private readonly List<UnitFilterIndexAsset.CatEntry> signatureBuffer =
        new List<UnitFilterIndexAsset.CatEntry>();

    public override IEnumerator OnExit()
    {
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

    private void InitializeHeadIconGrid()
    {
        if (HeadIcon_ScrollingArea == null || EquipHeadIcon == null) return;
        if (headIconScrollRect == null) headIconScrollRect = HeadIcon_ScrollingArea.GetComponentInParent<ScrollRect>();
        if (headIconScrollRect == null) return;

        headIconGrid = new VirtualizedScrollGrid<EquipListEntry>(
            new VirtualizedScrollGrid<EquipListEntry>.Settings
            {
                Content = HeadIcon_ScrollingArea,
                ScrollRect = headIconScrollRect,
                ItemPrefab = EquipHeadIcon,
                Columns = Mathf.Max(1, headIconColumns),
                CellWidth = Mathf.Max(1f, headIconCellWidth),
                CellHeight = Mathf.Max(1f, headIconCellHeight),
                PreloadRows = Mathf.Max(0, headIconPreloadRows),
                DisableAutoLayout = true
            },
            BindEquipHeadIcon
        );
        headIconGrid.Initialize();
    }

    private void BindEquipHeadIcon(GameObject iconGO, int _, EquipListEntry entry)
    {
        if (iconGO == null || entry.Source == null) return;
        iconGO.name = entry.Code;
        var setController = iconGO.GetComponent<EquipCatSetController>();
        if (setController == null) setController = iconGO.AddComponent<EquipCatSetController>();
        string key = entry.SaveId;
        int preferredTire = displayTireByCharacter.TryGetValue(key, out int cachedTire) ? cachedTire : -1;
        TierVisuals visuals = GetTierVisuals(entry);
        setController.Configure(
            entry.Rality,
            entry.Code,
            entry.Unlocked,
            visuals.Costs,
            OnEquipSetRequestedSelection,
            preferredTire,
            IsCharacterSelected(entry.Rality, entry.Code)
        );
    }

    /// <summary>
    /// 凑出一个角色四阶的图和部署耗费，第一次用到时才读。
    ///
    /// <para>
    /// 原先是在 LoadCharatersFromRality 里把所有已拥有角色的四阶 icon + data 全读一遍，
    /// 后期存档下这是上千次 LoadSync 卡在一帧里。现在只有真被滚到的角色才会读，
    /// 读完缓起来——EquipCatSetController 支持就地切阶，所以必须四阶一起给它，
    /// 不能只给当前阶。
    /// </para>
    ///
    /// <para>
    /// 部署耗费没存进索引：它是展示数值不是过滤条件，存进去只会多一份需要跟着
    /// 角色数值一起维护的副本，忘了重建索引就会显示旧值。
    /// </para>
    /// </summary>
    private TierVisuals GetTierVisuals(EquipListEntry entry)
    {
        string key = entry.SaveId;
        if (tierVisualsCache.TryGetValue(key, out TierVisuals cached)) return cached;

        var visuals = new TierVisuals { Icons = new Sprite[4], Costs = new int[4] };
        for (int t = 0; t < 4; t++)
        {
            if (!entry.Unlocked[t]) continue;
            var cd = BundledAddressables.LoadSync<CharacterData>(
                $"Units/Cat Units/{entry.Rality}/{entry.Code}/{t}/data");
            visuals.Costs[t] = cd != null ? cd.Cost : 0;
        }

        tierVisualsCache[key] = visuals;
        return visuals;
    }

    private void OnEquipSetRequestedSelection(int rality, string code, int tire)
    {
        displayTireByCharacter[$"{rality}{code}"] = tire;
        AddCharacterOrSwitchTire(rality, code, tire);
    }

    private void BuildDisplayTireCacheFromTeam()
    {
        displayTireByCharacter.Clear();
        if (char_codes == null) return;
        for (int i = 0; i < char_codes.Length; i++)
        {
            string cc = char_codes[i];
            if (!CharacterPlacer.TryParse(cc, true, out UnitIdentity identity) || !identity.IsValid) continue;
            if (identity.IsOpposite || !identity.AssetIsCat || identity.CharacterCode.Length < 5) continue;
            string key = identity.CharacterCode.Substring(0, 4);
            int tire = identity.CharacterCode[4] - '0';
            displayTireByCharacter[key] = tire;
        }
    }

    private bool IsCharacterSelected(int rarity, string code)
    {
        if (char_codes == null) return false;
        string key = $"{rarity}{code}";
        for (int i = 0; i < char_codes.Length; i++)
        {
            string cc = char_codes[i];
            if (!CharacterPlacer.TryParse(cc, true, out UnitIdentity identity) || !identity.IsValid) continue;
            if (identity.IsOpposite || !identity.AssetIsCat || identity.CharacterCode.Length < 4) continue;
            if (identity.CharacterCode.Substring(0, 4) == key) return true;
        }
        return false;
    }

}
