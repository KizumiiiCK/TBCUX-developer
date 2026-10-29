using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UI;

public class MainMenu : MonoBehaviour
{
    private static List<string[]> chapterNames = new List<string[]>()
    {
        new string[]{"World_I","World_II","World_III"},
        new string[]{"Future_I","Future_II"},
        new string[]{},
        new string[]{"LEGEND"},
        new string[]{"Dream_Pre"},
    };
    [Header("Buttons")]
    [SerializeField] private RectTransform TopBtns;
    [SerializeField] private Button StartgameBtn;
    [SerializeField] private Button OptionBtn;
    [SerializeField] private Button DevBtn;
    [SerializeField] private Button DevReturnBtn;
    [SerializeField] private Button FullCptReturnBtn;
    [SerializeField] private Button SubCptReturnBtn;
    [Header("Canvas")]
    [SerializeField] private GameObject devCanvas;
    [SerializeField] private GameObject fullCptCanvas;
    [SerializeField] private GameObject subCptCanvas;
    [SerializeField] private Transform FullChapterContent;
    [SerializeField] private Transform SubChapterContent;
    [SerializeField] private TMP_Text welcomeBackText;
    [Tooltip("The anniversary entry in the chapter list. Hidden unless a verified world date falls " +
             "inside the activity window.")]
    [SerializeField] private GameObject anniversaryChapter;
    //[SerializeField] private GameObject ChapterSelectionBtn;
    [Header("Prefab")]
    [SerializeField] private GameObject subChapter;

    private bool operating = false;
    private bool tagInShown;
    private GameObject optionInstance;
    private const string OptionPagePath = "UI/Pages/Options";
    private readonly List<GameObject> pooledSubChapterButtons = new List<GameObject>();
    private readonly Dictionary<string, Sprite> chapterCoverCache = new Dictionary<string, Sprite>();
    // Start is called before the first frame update
    private void Awake()
    {
        ShowTagInOnce();
        Input.multiTouchEnabled = false;
        // Hidden until proven otherwise, so a stale scene state can never leak the entry.
        SetAnniversaryEntriesVisible(false);
        // 可信日期现在住在 privateKV，Start 跑在开机拉取之前，只可能读到「未证明」。签到流程一旦
        // 确立今天是哪天就会发这个事件，届时再判一次。编辑器里没有 NotifyPlatformBootComplete，
        // 靠的就是这条路径。
        CheckInSystem.VerifiedTodayResolved += OnVerifiedTodayResolved;
        StartCoroutine(ApplyInitialLanguageRoutine());
    }

    private void OnDestroy()
    {
        CheckInSystem.VerifiedTodayResolved -= OnVerifiedTodayResolved;
    }

    private void OnVerifiedTodayResolved(DateTime today) => ApplyAnniversaryGate();

    private void Start()
    {
        ShowTagInOnce();

        Application.targetFrameRate = 30;
        ButtonInitializer();
        ApplyAnniversaryGate();
#if UNITY_WEBGL && !UNITY_EDITOR
        // Volume is owned by the platform settings page. Keep the start button locked until
        // UserLoginCheckPage finishes boot, otherwise a fast tap can enter a chapter against
        // an empty save cache.
        // Language is not ResetLanguage() here either: this branch picks the locale from the
        // Builda host in ApplyInitialLanguageRoutine (Awake), so main's ResetLanguage() call
        // would overwrite it with the stale PlayerPrefs value.
        operating = true;
#else
        ResetLanguage();
        SetBGMVolume();
        SetSEVolume();
#endif
        PlayerPrefs.SetString(UXPref.Login_Date, PlatformTimeSystem.Today.ToString());
    }

    /// <summary>
    /// Called once the boot gate has hydrated saves and read <c>whoami</c>. Unlocks the main menu.
    /// <para>
    /// The gate is re-applied here because the trusted world date now lives in privateKV: the
    /// <see cref="Start"/> pass runs before hydration, so it can only ever read "unproven" and
    /// hide the entries. This is the first moment the record is actually readable.
    /// </para>
    /// </summary>
    public void NotifyPlatformBootComplete()
    {
        operating = false;
        ApplyAnniversaryGate();
    }

    /// <summary>
    /// First thing on entering the game: wait for Unity Localization, then pick locale 0 (zh-CN)
    /// when the Builda host language is Chinese, otherwise locale 1 (en-US).
    /// </summary>
    private IEnumerator ApplyInitialLanguageRoutine()
    {
        yield return LocalizationSettings.InitializationOperation;

        int lang = 0;
#if UNITY_WEBGL && !UNITY_EDITOR
        string host = Builda.BuildaSDK.RuntimeLanguage();
        if (!string.IsNullOrWhiteSpace(host)
            && !host.Trim().StartsWith("zh", StringComparison.OrdinalIgnoreCase))
        {
            lang = 1;
        }
#else
        lang = PlayerPrefs.GetInt(UXPref.LANG, 0);
#endif
        ResetLanguage(lang);
    }

    public void ResetLanguage()
    {
        ResetLanguage(PlayerPrefs.GetInt(UXPref.LANG, 0));
    }

    public void ResetLanguage(int lang)
    {
        var locales = LocalizationSettings.AvailableLocales;
        if (locales == null || locales.Locales == null || locales.Locales.Count == 0) return;

        int index = lang == 1 && locales.Locales.Count > 1 ? 1 : 0;
        if (index >= locales.Locales.Count) return;

        PlayerPrefs.SetInt(UXPref.LANG, index);
        LocalizationSettings.SelectedLocale = locales.Locales[index];
    }

    /// <summary>
    /// Shows the anniversary entries only for a world date we actually trust.
    /// <para>
    /// The title screen runs ahead of the check-in flow, so it reads the trust rule out of
    /// <see cref="CheckInSystem.GetVerifiedToday"/>. An unproven date leaves the entries hidden
    /// rather than guessing, and the save is left untouched because deleting it needs the same
    /// proof that we are outside the window.
    /// </para>
    /// </summary>
    private void ApplyAnniversaryGate()
    {
        DateTime? today = CheckInSystem.GetVerifiedToday();
        SetAnniversaryEntriesVisible(today.HasValue && FirstAnniversarySchedule.IsWithinWindow(today.Value));
    }

    /// <summary>
    /// Both entries live or die together, so the gate is computed once and applied here. Either may
    /// be left unset — a scene that only uses one of the two is fine.
    /// </summary>
    private void SetAnniversaryEntriesVisible(bool visible)
    {
        if (anniversaryChapter != null) anniversaryChapter.SetActive(visible);
    }

    private void ShowTagInOnce()
    {
        if (tagInShown) return;
        tagInShown = true;

        GameObject prefab = Resources.Load<GameObject>("UI/Tag In");
        if (prefab != null) Instantiate(prefab);
    }
    private void ButtonInitializer()
    {
        TopBtns.localPosition = Vector2.zero;
        OptionBtn.onClick.AddListener(ShowOption);
        DevBtn.onClick.AddListener(ShowDeveloper);
        DevReturnBtn.onClick.AddListener(CloseDeveloper);
        StartgameBtn.onClick.AddListener(delegate { if (operating) return; ShowFullCpts(); });
        FullCptReturnBtn.onClick.AddListener(delegate { if (operating) return; StartCoroutine(ReturnToStart()); });
        FullChapterContent.GetChild(0).GetComponent<Button>().onClick.AddListener(delegate { if (operating) return; StartCoroutine(FullToSub(0)); });
        FullChapterContent.GetChild(1).GetComponent<Button>().onClick.AddListener(delegate { if (operating) return; StartCoroutine(FullToSub(1)); });
        FullChapterContent.GetChild(3).GetComponent<Button>().onClick.AddListener(delegate { if (operating) return; StartCoroutine(FullToSub(3)); });
        FullChapterContent.GetChild(4).GetComponent<Button>().onClick.AddListener(delegate { if (operating) return; StartCoroutine(FullToSub(4)); });
        SubCptReturnBtn.onClick.AddListener(delegate { if (operating) return; StartCoroutine(SubToFull()); });
    }
    private void ShowOption()
    {
        // 设置页已经是独立预制体，自己带返回按钮销毁自己，这里只负责生成。
        // optionInstance 判空防连点生成两个（MMOption 会写 PlayerPrefs，重开两份会互相覆盖）。
        if (optionInstance != null) return;
        GameObject prefab = Resources.Load<GameObject>(OptionPagePath);
        if (prefab == null)
        {
            Debug.LogError($"[MainMenu] Missing page prefab: {OptionPagePath}");
            return;
        }
        optionInstance = Instantiate(prefab);
    }
    private void ShowDeveloper()
    {
        devCanvas.SetActive(true);
    }
    private void CloseDeveloper()
    {
        devCanvas.SetActive(false);
    }
    private void ShowFullCpts()
    {
        TopBtns.localPosition = new Vector2(0, -1000);
        StartCoroutine(FullCptShow(true));
    }
    private IEnumerator FullCptShow(bool show)
    {
        float t = 0;
        float top = -200;
        float bottom = -1000;
        RectTransform rect = fullCptCanvas.transform.GetChild(1).GetComponent<RectTransform>();
        rect.anchoredPosition = new Vector3(0,show ? bottom:top,0);
        Vector3 target = new Vector3(0, show ? top : bottom, 0);

        fullCptCanvas.SetActive(true);
        while (t < 1)
        {
            t += Time.deltaTime;
            rect.anchoredPosition = Vector3.Lerp(rect.anchoredPosition, target, Time.deltaTime * 5);
            yield return new WaitForFixedUpdate();
        }
        rect.anchoredPosition = target;
        fullCptCanvas.SetActive(show);
    }
    private IEnumerator SubCptShow(bool show)
    {
        float t = 0;
        float top = -200;
        float bottom = -1000;
        RectTransform rect = subCptCanvas.transform.GetChild(1).GetComponent<RectTransform>();
        rect.anchoredPosition = new Vector3(0, show ? bottom : top, 0);
        Vector3 target = new Vector3(0, show ? top : bottom, 0);

        subCptCanvas.SetActive(true);
        while (t < 1)
        {
            t += Time.deltaTime;
            rect.anchoredPosition = Vector3.Lerp(rect.anchoredPosition, target, Time.deltaTime * 5);
            yield return new WaitForFixedUpdate();
        }
        rect.anchoredPosition = target;
        subCptCanvas.SetActive(show);
    }
    //Operating related
    private IEnumerator ReturnToStart()
    {
        operating = true;
        StartCoroutine(FullCptShow(false));
        yield return new WaitForSeconds(0.25f);
        TopBtns.localPosition = Vector2.zero;
        operating = false;
    }
    private IEnumerator FullToSub(int fc_num)
    {
        operating = true;
        StartCoroutine(FullCptShow(false));
        yield return new WaitForSeconds(0.25f);
        StartCoroutine(SubCptShow(true));
        for(int i = 1; i < SubChapterContent.childCount; i++)
        {
            Transform child = SubChapterContent.GetChild(i);
            child.gameObject.SetActive(false);
            pooledSubChapterButtons.Add(child.gameObject);
        }
        for(int i = 0;i< chapterNames[fc_num].Length; i++)
        {
            GameObject buttonObj = GetOrCreateSubChapterButton();
            Transform tsc = buttonObj.transform;
            tsc.SetParent(SubChapterContent);
            buttonObj.SetActive(true);
            tsc.localScale = Vector3.one * 0.9f;
            string chapterName = chapterNames[fc_num][i];
            tsc.GetComponent<ChapterButton>().chapterName = chapterName;
            if (!chapterCoverCache.TryGetValue(chapterName, out Sprite cover))
            {
                cover = Resources.Load<Sprite>($"LevelData/Chapters/CPImages/{chapterName}");
                chapterCoverCache[chapterName] = cover;
            }
            tsc.GetComponent<KiButton>().SetCover(cover);
        }
        operating = false;
    }
    private GameObject GetOrCreateSubChapterButton()
    {
        while (pooledSubChapterButtons.Count > 0)
        {
            int last = pooledSubChapterButtons.Count - 1;
            GameObject go = pooledSubChapterButtons[last];
            pooledSubChapterButtons.RemoveAt(last);
            if (go != null) return go;
        }
        return Instantiate(subChapter);
    }
    private IEnumerator SubToFull()
    {
        operating = true;
        StartCoroutine(SubCptShow(false));
        yield return new WaitForSeconds(0.25f);
        StartCoroutine(FullCptShow(true));
        operating = false;
    }
    public void SetBGMVolume()
    {
        float linear= PlayerPrefs.GetFloat(UXPref.BGM_PARAM, 0);
        float dB = linear <= 0 ? -80f : 20f * Mathf.Log10(linear);
        GameAudioMixer.SetVolumeDb(UXPref.BGM_PARAM, dB);
    }

    public void SetSEVolume()
    {
        float linear = PlayerPrefs.GetFloat(UXPref.SE_PARAM, 0);
        float dB = linear <= 0 ? -80f : 20f * Mathf.Log10(linear);
        GameAudioMixer.SetVolumeDb(UXPref.SE_PARAM, dB);
    }

    public void SetWelcomeBackMessage(string text)
    {
        if (welcomeBackText != null) welcomeBackText.text = text ?? string.Empty;
    }
}
