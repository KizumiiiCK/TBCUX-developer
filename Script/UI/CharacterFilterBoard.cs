using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 角色过滤面板。挂在 Resources/UI/FunctionalPanels/CharacterFilter 根节点上。
///
/// <para>
/// 和 <see cref="TalentUnlockBoard"/> 一样是功能面板而不是页面：Instantiate 到调用方
/// Canvas 底下，自己管自己的销毁，不进 FrameUIDisplayer 的页面栈。
/// </para>
///
/// <para>
/// 编辑的是传进来那份条件的**副本**，点确定才回调给调用方。取消 = 丢掉副本，
/// 所以面板上怎么点都不会影响背后的列表，直到确定为止。
/// </para>
/// </summary>
public class CharacterFilterBoard : MonoBehaviour
{
    public const string PrefabPath = "UI/FunctionalPanels/CharacterFilter";

    /// <summary>EA 图标用的单位预制体。和角色详情页的能力图标是同一个，保证尺寸样式一致。</summary>
    private const string IconUnitPrefabPath = "UI/IconUnitFilter";

    private const string LocalizationTable = UXPref.Localized_UI;
    private const string KeyAnd = "id:filter-and";
    private const string KeyOr = "id:filter-or";
    private const string KeyFound = "id:filter_find";
    private const string KeyNotFound = "id:filter_notfound";

    /// <summary>未选中的图标颜色。选中时恢复成白色。</summary>
    private static readonly Color UnselectedTint = new Color(0.35f, 0.35f, 0.35f, 1f);
    private static readonly Color SelectedTint = Color.white;

    /// <summary>调用方按页面传进来的开关。</summary>
    public class Options
    {
        /// <summary>显示稀有度组。敌人页为 false（敌人没有稀有度）。</summary>
        public bool ShowRarityGroup = true;

        /// <summary>
        /// 允许改「只看已获得」。编队页为 false：那里恒为只看已获得。
        ///
        /// <para>
        /// 为 false 时面板会把 Toggle 显示成「开 + 禁用」，并且<b>确定时还原</b>成
        /// 打开前的值——猫图鉴和编队页共用一份条件，把这个硬条件写回去会让玩家
        /// 回到图鉴时发现「只看已获得」莫名被打开了。
        /// </para>
        /// </summary>
        public bool AllowUnlockedToggle = true;

        /// <summary>SubTraits 用敌人图标（st-e-*）。</summary>
        public bool UseEnemySubTraitIcons = false;

        /// <summary>实时命中数。传 null 则不显示计数。</summary>
        public Func<CharacterFilterCriteria, int> HitCounter;

        /// <summary>候选总数，显示成 "命中 / 总数"。</summary>
        public int TotalCount;
    }

    [Header("Structure")]
    [Tooltip("全屏遮罩，拦住面板底下的点击。")]
    [SerializeField] private GameObject blocker;
    [Tooltip("稀有度按钮的父物体，子物体顺序 = 稀有度 0..6。")]
    [SerializeField] private Transform rarityList;
    [Tooltip("Traits 图标的父物体，子物体顺序与 IndexViewer.TraitsList 一致。")]
    [SerializeField] private Transform traitsList;
    [SerializeField] private Transform subTraitsList;
    [SerializeField] private Transform careerList;

    [Header("EA Group")]
    [SerializeField] private RectTransform eaContent;
    [SerializeField] private ScrollRect eaScrollRect;

    [Header("Controls")]
    [SerializeField] private Toggle unlockedToggle;
    [SerializeField] private Button andOrButton;
    [SerializeField] private TMP_Text andOrText;
    [SerializeField] private TMP_Text hitCountText;
    [SerializeField] private TMP_Text disabledHintText;

    [Header("Buttons")]
    [SerializeField] private Button confirmButton;
    [SerializeField] private Button cancelButton;
    [SerializeField] private Button resetButton;

    [Header("Tuning")]
    [Tooltip("额外排除的 EA nameCode，如 N:a:33。留空则只用 FilterIconCatalog 的默认排除。")]
    [SerializeField] private string[] extraExcludedEACodes;

    // ── 运行时状态 ────────────────────────────────────────────────────
    /// <summary>编辑副本。确定前的所有点击都只改它。</summary>
    private CharacterFilterCriteria draft;
    /// <summary>打开时的原始条件，用来判断「什么都没改」。</summary>
    private CharacterFilterCriteria original;
    private Options options;
    private Action<CharacterFilterCriteria> onConfirm;

    private readonly List<Image> rarityIcons = new List<Image>();
    private readonly List<Image> traitIcons = new List<Image>();
    private readonly List<Image> subTraitIcons = new List<Image>();
    private readonly List<Image> careerIcons = new List<Image>();
    /// <summary>EA 按钮的 nameCode，下标与 eaIcons 对齐。</summary>
    private readonly List<string> eaCodes = new List<string>();
    private readonly List<Image> eaIcons = new List<Image>();

    private bool initialized;
    /// <summary>只有自己上过锁才负责解锁，免得把别人的进行中状态清掉。</summary>
    private bool pageLocked;
    private UICanvasMain owner;
    /// <summary>本地化回调是异步的，面板可能已经销毁；用它挡住迟到的回调。</summary>
    private bool destroyed;

    private void Awake()
    {
        AutoCacheRefs();
        BindStaticEvents();
        // Initialize 之前先别让人点出事故
        if (confirmButton != null) confirmButton.interactable = false;
    }

    /// <summary>
    /// 按名字找引用。预制体上不用手拖二十几个字段——漏拖一个就是运行时空引用，
    /// 而且 Inspector 上看不出来哪个漏了。名字对不上时再回退到按组件类型搜。
    /// </summary>
    private void AutoCacheRefs()
    {
        if (blocker == null) blocker = FindChild("Blocker")?.gameObject;
        if (rarityList == null) rarityList = FindChild("RalityButtons");

        // 三组图标的实际结构是 xxxlist/container_xxx/图标，字段要指向装图标的那一层。
        if (traitsList == null) traitsList = FindChild("container_trait") ?? FindChild("traitlist");
        if (subTraitsList == null) subTraitsList = FindChild("container_sub") ?? FindChild("subtraitlist");
        if (careerList == null) careerList = FindChild("container_career") ?? FindChild("carearlist");

        if (eaScrollRect == null)
        {
            var scroll = FindChild("Effect_scolls");
            if (scroll != null) eaScrollRect = scroll.GetComponent<ScrollRect>();
            if (eaScrollRect == null) eaScrollRect = GetComponentInChildren<ScrollRect>(true);
        }
        if (eaContent == null && eaScrollRect != null) eaContent = eaScrollRect.content;

        if (unlockedToggle == null)
        {
            var t = FindChild("Toggle-unlock");
            unlockedToggle = t != null ? t.GetComponent<Toggle>() : GetComponentInChildren<Toggle>(true);
        }
        if (andOrButton == null)
        {
            var t = FindChild("ANDOR");
            if (t != null)
            {
                andOrButton = t.GetComponent<Button>();
                if (andOrText == null) andOrText = t.GetComponentInChildren<TMP_Text>(true);
            }
        }
        if (hitCountText == null) hitCountText = FindText("HitCountText");
        if (disabledHintText == null) disabledHintText = FindText("DisabledHintText");

        if (confirmButton == null) confirmButton = FindButton("Confirm");
        // 预制体里拼成了 Cancle，两种都认一下，免得改名之后静默失效。
        if (cancelButton == null) cancelButton = FindButton("Cancel") ?? FindButton("Cancle");
        if (resetButton == null) resetButton = FindButton("Reset");
    }

    private Transform FindChild(string n)
    {
        var all = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] != null && all[i].name == n) return all[i];
        }
        return null;
    }

    private TMP_Text FindText(string n)
    {
        var t = FindChild(n);
        return t != null ? t.GetComponent<TMP_Text>() : null;
    }

    private Button FindButton(string n)
    {
        var t = FindChild(n);
        return t != null ? t.GetComponent<Button>() : null;
    }

    private void BindStaticEvents()
    {
        if (andOrButton != null) andOrButton.onClick.AddListener(OnAndOrClicked);
        if (confirmButton != null) confirmButton.onClick.AddListener(OnConfirmClicked);
        if (cancelButton != null) cancelButton.onClick.AddListener(Close);
        if (resetButton != null) resetButton.onClick.AddListener(OnResetClicked);
        if (unlockedToggle != null) unlockedToggle.onValueChanged.AddListener(OnUnlockedToggled);
    }

    /// <summary>
    /// 打开面板。
    /// </summary>
    /// <param name="current">当前生效的条件。面板改的是它的副本，不会就地改它。</param>
    /// <param name="confirmed">点确定且条件真的有变化时回调。没变化就不调，调用方不用自己判。</param>
    public void Initialize(
        UICanvasMain ownerCanvas,
        CharacterFilterCriteria current,
        Options opts,
        Action<CharacterFilterCriteria> confirmed)
    {
        owner = ownerCanvas;
        options = opts ?? new Options();
        onConfirm = confirmed;
        original = current != null ? current.Clone() : CharacterFilterCriteria.Default();
        draft = original.Clone();

        // 编队页：显示成「开 + 禁用」才符合实际行为。这一改只影响副本，
        // OnConfirmClicked 会在写回前还原，所以不会污染跟猫图鉴共用的那份条件。
        if (options != null && !options.AllowUnlockedToggle) draft.UnlockedOnly = true;

        // 面板开着的时候按返回键应该关面板而不是退页。
        if (owner != null && !pageLocked)
        {
            owner.SetPageInProgress(true);
            pageLocked = true;
        }

        if (!initialized)
        {
            if (extraExcludedEACodes != null && extraExcludedEACodes.Length > 0)
                FilterIconCatalog.SetExtraExclusions(extraExcludedEACodes);

            CacheFixedGroup(rarityList, rarityIcons);
            CacheFixedGroup(traitsList, traitIcons);
            CacheFixedGroup(subTraitsList, subTraitIcons);
            CacheFixedGroup(careerList, careerIcons);
            BuildEAGroup();
            initialized = true;
        }

        ApplySubTraitIconSet();
        ApplyGroupVisibility();
        BindGroupHandlers();
        RefreshAll();
    }

    /// <summary>
    /// 缓存固定组的图标。子物体索引就是条件的位序，
    /// 所以这里不能跳过任何一个，否则后面的全体错位。
    /// </summary>
    private void CacheFixedGroup(Transform parent, List<Image> into)
    {
        into.Clear();
        if (parent == null) return;
        for (int i = 0; i < parent.childCount; i++)
        {
            into.Add(parent.GetChild(i).GetComponent<Image>());
        }
    }

    /// <summary>
    /// 生成 EA 图标按钮。数量由 <see cref="FilterIconCatalog"/> 决定（当前 79 个），
    /// 缺图的条件已经在那边筛掉了。
    /// </summary>
    private void BuildEAGroup()
    {
        eaCodes.Clear();
        eaIcons.Clear();
        if (eaContent == null)
        {
            Debug.LogError("[CharacterFilterBoard] Missing EA scroll content; the ability group will be empty.");
            return;
        }

        var prefab = Resources.Load<GameObject>(IconUnitPrefabPath);
        if (prefab == null)
        {
            Debug.LogError($"[CharacterFilterBoard] Missing icon unit prefab at Resources/{IconUnitPrefabPath}");
            return;
        }

        // 重开面板时不该叠加。面板本身是用完就销毁的，这里只是防御性清理。
        for (int i = eaContent.childCount - 1; i >= 0; i--)
            Destroy(eaContent.GetChild(i).gameObject);

        var codes = FilterIconCatalog.EACodes;
        for (int i = 0; i < codes.Count; i++)
        {
            string code = codes[i];
            var go = Instantiate(prefab, eaContent, false);
            go.name = code;

            var img = go.GetComponent<Image>();
            if (img != null) img.sprite = EAIconResolver.LoadByNameCode(code);

            // IconButton 是详情页的「点图标弹说明」，在过滤面板里点击要用来选中，
            // 两个行为会打打架，所以把它关掉。
            var iconButton = go.GetComponent<IconButton>();
            if (iconButton != null) iconButton.enabled = false;

            var btn = go.GetComponent<Button>();
            if (btn != null)
            {
                btn.onClick.RemoveAllListeners();
                string captured = code;
                btn.onClick.AddListener(() => ToggleEACode(captured));
            }

            eaCodes.Add(code);
            eaIcons.Add(img);
        }
    }

    /// <summary>
    /// SubTraits 的图标分猫（st-*）和敌（st-e-*）。预制体里摆的是猫的，
    /// 敌人页在这里换成敌人的一套——哪一组没换对，玩家会看到不存在的条件。
    /// </summary>
    private void ApplySubTraitIconSet()
    {
        bool enemy = options != null && options.UseEnemySubTraitIcons;
        for (int i = 0; i < subTraitIcons.Count; i++)
        {
            if (subTraitIcons[i] == null) continue;
            var sprite = EAIconResolver.TryLoadByNameCode(FilterIconCatalog.SubTraitCode(i, enemy));
            if (sprite != null) subTraitIcons[i].sprite = sprite;
        }
    }

    /// <summary>按页面隐藏用不到的组。</summary>
    private void ApplyGroupVisibility()
    {
        bool showRarity = options == null || options.ShowRarityGroup;
        if (rarityList != null) rarityList.gameObject.SetActive(showRarity);
        // 隐藏不等于不生效：编队页不显示稀有度组，但它自己按当前页的稀有度过滤，
        // 所以这里不能顺手把 draft.Rarities 清掉。

        if (unlockedToggle != null)
        {
            bool allow = options == null || options.AllowUnlockedToggle;
            unlockedToggle.interactable = allow;
        }
    }

    /// <summary>
    /// 给固定组的按钮接事件。每次 Initialize 重新接，所以要先 RemoveAllListeners；
    /// 不清的话重开面板后一次点击会触发多次 Toggle，等于没反应。
    /// </summary>
    private void BindGroupHandlers()
    {
        BindGroup(rarityList, i => ToggleSetValue(draft.Rarities, i));
        BindGroup(traitsList, i => ToggleSetValue(draft.Traits, i));
        BindGroup(subTraitsList, i => ToggleSetValue(draft.SubTraits, i));
        BindGroup(careerList, i => ToggleSetValue(draft.Careers, i));
    }

    private void BindGroup(Transform parent, Action<int> onIndex)
    {
        if (parent == null) return;
        for (int i = 0; i < parent.childCount; i++)
        {
            var btn = parent.GetChild(i).GetComponent<Button>();
            if (btn == null) continue;
            btn.onClick.RemoveAllListeners();
            int captured = i;
            btn.onClick.AddListener(() => onIndex(captured));
        }
    }

    // ── 交互 ──────────────────────────────────────────────────────────

    private void ToggleSetValue(HashSet<int> set, int value)
    {
        if (set == null) return;
        if (!set.Remove(value)) set.Add(value);
        RefreshAll();
    }

    private void ToggleEACode(string code)
    {
        if (string.IsNullOrEmpty(code)) return;
        if (!draft.EACodes.Remove(code)) draft.EACodes.Add(code);
        RefreshAll();
    }

    private void OnAndOrClicked()
    {
        draft.Mode = draft.Mode == CharacterFilterMode.And
            ? CharacterFilterMode.Or
            : CharacterFilterMode.And;
        RefreshAll();
    }

    private void OnUnlockedToggled(bool on)
    {
        if (draft == null) return;
        // 编队页不允许改。Toggle 已经设了 interactable=false，这里再拦一道：
        // 代码里 SetIsOnWithoutNotify 用错地方也会进来。
        if (options != null && !options.AllowUnlockedToggle)
        {
            if (unlockedToggle != null) unlockedToggle.SetIsOnWithoutNotify(draft.UnlockedOnly);
            return;
        }
        draft.UnlockedOnly = on;
        RefreshAll();
    }

    private void OnResetClicked()
    {
        bool enemy = options != null && options.UseEnemySubTraitIcons;
        var fresh = enemy
            ? CharacterFilterCriteria.DefaultForEnemy()
            : CharacterFilterCriteria.Default();
        draft.CopyFrom(fresh);
        // 编队页的「只看已获得」是硬条件，重置不该把它关掉。
        if (options != null && !options.AllowUnlockedToggle) draft.UnlockedOnly = true;
        RefreshAll();
    }

    private void OnConfirmClicked()
    {
        if (draft == null) return;
        // 命中 0 时不允许提交。空列表会让详情面板停在上一只角色上，
        // 而那只角色已经不在列表里，升级/进化按钮却还能点——状态不一致。
        if (lastHitCount == 0) return;

        // 还原强制开启的「只看已获得」：它是编队页的显示用硬条件，不属于共享条件。
        // 写回去的话，玩家回到猫图鉴会发现未拥有的猫全没了。
        if (options != null && !options.AllowUnlockedToggle) draft.UnlockedOnly = original.UnlockedOnly;

        // 条件没变就不回调：调用方会因此重建列表、丢掉滚动位置，
        // 而玩家根本什么都没改，那个跳动很突偶。
        if (!draft.ContentEquals(original)) onConfirm?.Invoke(draft.Clone());
        Close();
    }

    // ── 刷新 ──────────────────────────────────────────────────────────

    private void RefreshAll()
    {
        RefreshGroupTints();
        // 必须先算命中数：RefreshControls 要拿它决定确定按钮能不能点。
        RefreshHitCount();
        RefreshControls();
    }

    private void RefreshGroupTints()
    {
        ApplyTints(rarityIcons, draft.Rarities);
        ApplyTints(traitIcons, draft.Traits);
        ApplyTints(subTraitIcons, draft.SubTraits);
        ApplyTints(careerIcons, draft.Careers);

        for (int i = 0; i < eaIcons.Count; i++)
        {
            if (eaIcons[i] == null) continue;
            eaIcons[i].color = draft.EACodes.Contains(eaCodes[i]) ? SelectedTint : UnselectedTint;
        }
    }

    /// <summary>
    /// 选中态用变暗表示未选，而不是加选中框。
    ///
    /// <para>
    /// 稀有度按钮的底图自带颜色（绿/青/紫/……），整组变暗时还能分辨出是哪个，
    /// 而且这样不需要预制体里多摆 102 个选中框子物体。
    /// </para>
    /// </summary>
    private static void ApplyTints(List<Image> icons, HashSet<int> selected)
    {
        for (int i = 0; i < icons.Count; i++)
        {
            if (icons[i] == null) continue;
            icons[i].color = selected.Contains(i) ? SelectedTint : UnselectedTint;
        }
    }

    private void RefreshControls()
    {
        if (unlockedToggle != null) unlockedToggle.SetIsOnWithoutNotify(draft.UnlockedOnly);

        if (andOrText != null)
        {
            string key = draft.Mode == CharacterFilterMode.And ? KeyAnd : KeyOr;
            SetLocalized(andOrText, key);
        }
        // 只有一个能力条件时 AND 和 OR 结果完全一样，让按钮可点只会让玩家
        // 以为自己改了什么。
        if (andOrButton != null)
        {
            int abilityCount = draft.Traits.Count + draft.SubTraits.Count
                               + draft.Careers.Count + draft.EACodes.Count;
            andOrButton.interactable = abilityCount > 1;
        }

        if (confirmButton != null) confirmButton.interactable = lastHitCount != 0;
    }

    /// <summary>
    /// 上一次算出的命中数。-1 = 调用方没提供计数器，此时不拦确定（无法判断）。
    /// </summary>
    private int lastHitCount = -1;

    private void RefreshHitCount()
    {
        int hits = -1;
        if (options != null && options.HitCounter != null)
        {
            // 空条件也要算：那是合法状态（回退到稀有度 0），玩家应该看到「9 / 245」
            // 而不是一片空白。
            hits = options.HitCounter(draft);
        }
        lastHitCount = hits;

        if (hitCountText != null)
        {
            if (hits < 0)
            {
                hitCountText.text = string.Empty;
            }
            else
            {
                int total = options != null ? options.TotalCount : 0;
                // 前缀走本地化（「Filtered: 」/「找到角色：」），数字拼在后面。
                SetLocalized(hitCountText, KeyFound, prefix => $"{prefix}{hits} / {total}");
            }
        }

        if (disabledHintText != null)
        {
            bool noHit = hits == 0;
            disabledHintText.gameObject.SetActive(noHit);
            if (noHit) SetLocalized(disabledHintText, KeyNotFound);
        }
    }

    private void SetLocalized(TMP_Text target, string key, Func<string, string> format = null)
    {
        if (target == null) return;
        LocalizationHelper.GetLocalizedText(LocalizationTable, key, text =>
        {
            // 本地化回调是异步的，面板可能已经被关掉了。
            if (destroyed || target == null) return;
            string resolved = text ?? key;
            target.text = format != null ? format(resolved) : resolved;
        });
    }

    // ── 创建入口 ──────────────────────────────────────────────────────

    /// <summary>
    /// 生成并打开面板。调用方只需要给 parent 和当前条件，不用管预制体路径。
    /// </summary>
    public static CharacterFilterBoard Open(
        Transform parent,
        UICanvasMain owner,
        CharacterFilterCriteria current,
        Options opts,
        Action<CharacterFilterCriteria> onConfirm)
    {
        var prefab = Resources.Load<GameObject>(PrefabPath);
        if (prefab == null)
        {
            Debug.LogError($"[CharacterFilterBoard] Missing prefab at Resources/{PrefabPath}");
            return null;
        }

        var go = Instantiate(prefab, parent, false);
        var board = go.GetComponent<CharacterFilterBoard>();
        if (board == null)
        {
            Debug.LogError("[CharacterFilterBoard] Prefab is missing the CharacterFilterBoard component.");
            Destroy(go);
            return null;
        }

        board.Initialize(owner, current, opts, onConfirm);
        return board;
    }

    public void Close() => Destroy(gameObject);

    private void OnDestroy()
    {
        destroyed = true;
        if (pageLocked)
        {
            if (owner != null) owner.SetPageInProgress(false);
            pageLocked = false;
        }
    }
}
