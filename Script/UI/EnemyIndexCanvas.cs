using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.Localization.SmartFormat.Core.Parsing;
using UnityEngine.UI;

public class EnemyIndexCanvas : UICanvasMain
{
    private struct EnemyListEntry
    {
        /// <summary>索引里的条目，带 code 和 number。</summary>
        public UnitFilterIndexAsset.EnemyEntry Source;
        public bool Unlocked;

        public string Code => Source.code;
    }

    private GameObject mainCamera;
    public string current_code = "e002";
    private GameObject current_display_character;
    [SerializeField] private Button Animation_switch_btn;
    /// <summary>
    /// 打开过滤面板。EnemyIndexCanvas 原先没有这个按钮，需要在预制体上新加一个。
    /// 留空也能跑——只是玩家改不了条件，列表恒为全部敌人。
    /// </summary>
    [SerializeField] private Button Filter_btn;
    [SerializeField] private Image background;
    [SerializeField] private TMP_Text name_txt;
    [SerializeField] private Sprite UnknownImage;
    [Header("Instantiators")]
    [SerializeField] private RectTransform HeadIcon_ScrollingArea;
    [SerializeField] private ScrollRect headIconScrollRect;
    [SerializeField] private GameObject EnemyHeadIcon;
    private int headIconColumns = 4;
    private float headIconCellWidth = 128f;
    private float headIconCellHeight = 128f;
    private int headIconPreloadRows = 10;
    /// <summary>分帧绑定时每帧最多新绑几个条目。</summary>
    private int headIconBindPerFrame = 12;
    //[SerializeField] private CustomScrollbar scrollbar_setting;
    [SerializeField] private GameObject indexUnit;
    [SerializeField] private IndexViewer IV;
    private bool UnityAnimated = false;
    private int current_animation_num = 0;
    private int playableAnimCount = 4;
    [Header("Main Controllers")]
    private BaseCanvas baseCanvas;
    //

    private static bool indexShowAll = false;
    private readonly List<EnemyListEntry> enemyListEntries = new List<EnemyListEntry>();
    /// <summary>过滤结果的中转缓冲。复用同一个 List，免得每次换条件都产生垃圾。</summary>
    private readonly List<UnitFilterIndexAsset.EnemyEntry> filterMatchedEnemies =
        new List<UnitFilterIndexAsset.EnemyEntry>();
    private VirtualizedScrollGrid<EnemyListEntry> headIconGrid;
    private Coroutine loadEnemiesRoutine;
    private Coroutine showCharacterRoutine;

    // Start is called before the first frame update
    void Start()
    {
        mainCamera = GameObject.Find("Main Camera");
        GetComponent<Canvas>().worldCamera=mainCamera.GetComponent<Camera>();
        baseCanvas=GameObject.Find("BaseCanvas").GetComponent<BaseCanvas>();
        InitializeButtons();
        InitializeHeadIconGrid();
        LoadEnemies();
        UpdateBackground();
    }
    public void LoadEnemies(bool resetScrollPosition = true)
    {
        if (loadEnemiesRoutine != null) StopCoroutine(loadEnemiesRoutine);
        loadEnemiesRoutine = StartCoroutine(LoadEnemiesRoutine(resetScrollPosition));
    }

    private IEnumerator LoadEnemiesRoutine(bool resetScrollPosition)
    {
        // 原先这里是 998 次 BundledAddressables.Exists 加上每个存在的敌人一次 LoadSync，
        // 全部压在进页的那一帧里。现在直接读索引。
        yield return UnitFilterIndex.EnsureBuilt();

        CharacterFilterQuery.CollectEnemies(CharacterFilterSession.Enemy, filterMatchedEnemies, indexShowAll);

        enemyListEntries.Clear();
        for (int i = 0; i < filterMatchedEnemies.Count; i++)
        {
            var source = filterMatchedEnemies[i];
            enemyListEntries.Add(new EnemyListEntry
            {
                Source = source,
                Unlocked = indexShowAll || EnemyMeetSave.GetUnlocked(source.number)
            });
        }

        if (headIconGrid != null)
        {
            // 4 列 × 预载 10 行，一次 SetData 要在单帧里绑 100 多个条目，所以分帧。
            yield return headIconGrid.SetDataStaggered(enemyListEntries, headIconBindPerFrame, resetScrollPosition);
        }

        loadEnemiesRoutine = null;
        // 展示列表首项而不是写死的 e002：过滤之后 e002 很可能根本不在列表里，
        // 那样详情面板会停在一个列表上看不到的敌人身上。
        if (enemyListEntries.Count > 0) ShowCertainCharacter(enemyListEntries[0].Code);
    }
    public void ShowCertainCharacter(string char_code, bool resetAnimation=true)
    {
        if (showCharacterRoutine != null) StopCoroutine(showCharacterRoutine);
        showCharacterRoutine = StartCoroutine(ShowCertainCharacterRoutine(char_code, resetAnimation));
    }

    private IEnumerator ShowCertainCharacterRoutine(string char_code, bool resetAnimation)
    {
        current_code = char_code;
        if (!resetAnimation)
        {
            showCharacterRoutine = null;
            yield break;
        }

        var list = new BundledAddressables.PrewarmList();
        BattlePrewarm.AddUnit(list, false, current_code);
        list.Add<GameObject>("Units/Enemy Units/enemyunit");
        yield return BundledAddressables.PrewarmRoutine(list);

        Application.targetFrameRate = 30;
        if (current_display_character != null) DestroyImmediate(current_display_character.gameObject);
        CharacterData CD = CharacterVisualLoader.LoadCharacterData(false, current_code);
        if (CD == null)
        {
            Debug.LogWarning($"[EnemyIndexCanvas] Missing enemy data for {current_code}");
            showCharacterRoutine = null;
            yield break;
        }
        current_display_character = CharacterSummoner.CreateACharacter(false, current_code, true);
        if (current_display_character != null)
        {
            CharacterSummoner.SetCharacterPosition(current_display_character,
                mainCamera.transform.position + new Vector3(CD.UNITYAnimated ? 2 : 0, -4, 10));
            CharacterVisualLoader.ResetAnimationOrderLayer(current_display_character, "UI", 3);
            UnityAnimated = CD.UNITYAnimated;
            current_animation_num = 0;
            playableAnimCount = CharacterVisualLoader.GetPlayableAnimCount(
                current_display_character, UnityAnimated, false, current_code, CD);
            CharacterVisualLoader.SwitchAnimation(current_display_character, UnityAnimated, current_animation_num);
            if (UnityAnimated) current_display_character.transform.localScale *= 1.25f;
        }
        IV.ShowCharacterDetails(CD, false, 1);
        LocalizationHelper.GetLocalizedText(UXPref.Localized_UnitNames, current_code, localizedText => name_txt.text = localizedText ?? current_code);
        showCharacterRoutine = null;
    }
    public void InitializeButtons()
    {
        Animation_switch_btn.onClick.AddListener(SwitchAnimation);
        if (Filter_btn != null) Filter_btn.onClick.AddListener(OpenCharacterFilter);
    }

    private void OpenCharacterFilter()
    {
        CharacterFilterBoard.Open(
            transform,
            this,
            CharacterFilterSession.Enemy,
            new CharacterFilterBoard.Options
            {
                // 敌人没有稀有度。
                ShowRarityGroup = false,
                // indexShowAll 开着时所有敌人都算已遭遇，这个开关就没意义了，
                // 但仍然让它可点——玩家关掉调试开关后期望它还在。
                AllowUnlockedToggle = true,
                UseEnemySubTraitIcons = true,
                TotalCount = UnitFilterIndex.Enemies.Count,
                HitCounter = c => CharacterFilterQuery.CountEnemies(c, indexShowAll),
            },
            confirmed =>
            {
                CharacterFilterSession.Enemy.CopyFrom(confirmed);
                LoadEnemies();
            });
    }
    private void SwitchAnimation()
    {
        if (current_display_character == null) return;
        int count = playableAnimCount > 0 ? playableAnimCount : 4;
        current_animation_num = (current_animation_num + 1) % count;
        CharacterVisualLoader.SwitchAnimation(current_display_character, UnityAnimated, current_animation_num);
    }
    private void BackToBase()
    {
        //baseCanvas.EnemyBacktoBase();
        baseCanvas.SubBacktoBase();
    }
    public void ShowChangeBGPage()
    {
        Transform t = Instantiate(Resources.Load<GameObject>("UI/ChangeBackgroundPage")).transform;
        t.SetParent(gameObject.transform, false);
        t.localScale = Vector3.one;
        t.position = Vector3.zero;
        if (current_display_character != null) Destroy(current_display_character);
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
        ShowCertainCharacter(current_code);
    }
    private void OnDestroy()
    {
        if (loadEnemiesRoutine != null) StopCoroutine(loadEnemiesRoutine);
        if (showCharacterRoutine != null) StopCoroutine(showCharacterRoutine);
        Destroy(current_display_character);
        if (headIconGrid != null) headIconGrid.Dispose();
    }

    private void InitializeHeadIconGrid()
    {
        if (HeadIcon_ScrollingArea == null || EnemyHeadIcon == null) return;
        if (headIconScrollRect == null) headIconScrollRect = HeadIcon_ScrollingArea.GetComponentInParent<ScrollRect>();
        if (headIconScrollRect == null) return;

        headIconGrid = new VirtualizedScrollGrid<EnemyListEntry>(
            new VirtualizedScrollGrid<EnemyListEntry>.Settings
            {
                Content = HeadIcon_ScrollingArea,
                ScrollRect = headIconScrollRect,
                ItemPrefab = EnemyHeadIcon,
                Columns = Mathf.Max(1, headIconColumns),
                CellWidth = Mathf.Max(1f, headIconCellWidth),
                CellHeight = Mathf.Max(1f, headIconCellHeight),
                PreloadRows = Mathf.Max(0, headIconPreloadRows),
                DisableAutoLayout = true
            },
            BindEnemyHeadIcon
        );
        headIconGrid.Initialize();
    }

    private static string GetEnemyIconAddress(string code) => $"Units/Enemy Units/{code}/enemy_icon";

    private void BindEnemyHeadIcon(GameObject iconGO, int _, EnemyListEntry data)
    {
        if (iconGO == null || data.Source == null) return;

        var image = iconGO.GetComponent<Image>();
        if (image != null)
        {
            if (!data.Unlocked)
            {
                AsyncIconLoader.Instance.Cancel(iconGO);
                image.sprite = UnknownImage;
            }
            else
            {
                AsyncIconLoader.Instance.Load(iconGO, GetEnemyIconAddress(data.Code),
                    sprite => { if (image != null) image.sprite = sprite; });
            }
        }

        var button = iconGO.GetComponent<Button>();
        if (button != null)
        {
            button.interactable = data.Unlocked;
            button.onClick.RemoveAllListeners();
            if (data.Unlocked)
            {
                string code = data.Code;
                button.onClick.AddListener(() => ShowCertainCharacter(code));
            }
        }
    }
    public override IEnumerator OnEnter()
    {
        if (FrameUI != null)
        {
            FrameUI.OpenDoor();
            yield return new WaitForSecondsRealtime(FrameUIAnimations.DoorDuration);
        }
    }

    public override IEnumerator OnExit()
    {
        if (FrameUI != null)
        {
            FrameUI.CloseDoor();
            yield return new WaitForSecondsRealtime(FrameUIAnimations.DoorDuration);
        }
    }
}
