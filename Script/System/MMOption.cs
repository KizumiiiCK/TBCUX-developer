using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UI;

public class MMOption : MonoBehaviour
{
    [SerializeField] private Button[] languageToggles;
    [SerializeField] private Slider bgmSlider;
    [SerializeField] private Slider seSlider;
    [Header("Navigation")]
    [SerializeField] private Button returnButton;
    [Header("Account Actions")]
    [Tooltip("把「账号操作」标题和 upload / delete 一起装进来的空物体。战斗里整块隐藏用。")]
    [SerializeField] private GameObject accountActionsRoot;
    [SerializeField] private Button uploadAccountButton;
    [SerializeField] private Button deleteAccountButton;
    [Header("Gameplay Options")]
    [SerializeField] private Toggle skipRepeatPlotToggle;
    [SerializeField] private Toggle noBattleEffectsToggle;
    [SerializeField] private Toggle noBattleEmotionToggle;
    [SerializeField] private Toggle noPauseInspectToggle;
    [SerializeField] private Toggle defaultDoubleSpeedToggle;
    [Header("Challenge Options")]
    [Tooltip("这两项必须在进关前开才生效，关卡进行中改动不影响当前关。")]
    [SerializeField] private Toggle noInstinctToggle;
    [SerializeField] private Toggle noProficiencyToggle;

    private const string UploadAccountPagePath = "UI/Pages/user/TransferAccount";
    private const string LoginCheckPagePath = "UI/Pages/user/UserLoginCheckPage";
    private const string DeleteAccountPagePath = "UI/Pages/user/DeleteAccount";

    private int lang = 0;
    private bool accountActionsAllowed = true;
    // Start is called before the first frame update
    void Start()
    {
        // Platform settings page owns music/SFX mute and language. Hiding the in-game controls
        // avoids a mixer slider that cannot reach host-played BGM, and a language toggle that
        // fights RuntimeLanguage(). Prefab references stay so Editor Play Mode still has them.
#if UNITY_WEBGL && !UNITY_EDITOR
        if (bgmSlider != null) bgmSlider.gameObject.SetActive(false);
        if (seSlider != null) seSlider.gameObject.SetActive(false);
        if (languageToggles != null)
        {
            for (int i = 0; i < languageToggles.Length; i++)
            {
                if (languageToggles[i] != null) languageToggles[i].gameObject.SetActive(false);
            }
        }
#else
        bgmSlider.onValueChanged.AddListener(SetBGMVolume);
        seSlider.onValueChanged.AddListener(SetSEVolume);
        // languageToggles 以前只有声明没人读，预制体里 CHN/ENG 也没连 onClick，
        // 语言切换是断的。这里按数组下标当语种索引补上。
        if (languageToggles != null)
        {
            for (int i = 0; i < languageToggles.Length; i++)
            {
                if (languageToggles[i] == null) continue;
                int index = i;  // 闭包要取副本，否则每个按钮拿到的都是 Length
                languageToggles[i].onClick.AddListener(() => ResetLanguage(index));
            }
        }
        if (uploadAccountButton != null)
            uploadAccountButton.onClick.AddListener(OpenUploadAccountPage);
        if (deleteAccountButton != null)
            deleteAccountButton.onClick.AddListener(OpenDeleteAccountPage);
        ApplyAccountActionsVisibility();
#endif
        if (returnButton != null)
            returnButton.onClick.AddListener(Close);
        if (skipRepeatPlotToggle != null)
            skipRepeatPlotToggle.onValueChanged.AddListener(SetSkipRepeatPlot);
        if (noBattleEffectsToggle != null)
            noBattleEffectsToggle.onValueChanged.AddListener(SetNoBattleEffects);
        if (noBattleEmotionToggle != null)
            noBattleEmotionToggle.onValueChanged.AddListener(SetNoBattleEmotion);
        if (noPauseInspectToggle != null)
            noPauseInspectToggle.onValueChanged.AddListener(SetNoPauseInspect);
        if (defaultDoubleSpeedToggle != null)
            defaultDoubleSpeedToggle.onValueChanged.AddListener(SetDefaultDoubleSpeed);
        if (noInstinctToggle != null)
            noInstinctToggle.onValueChanged.AddListener(SetNoInstinct);
        if (noProficiencyToggle != null)
            noProficiencyToggle.onValueChanged.AddListener(SetNoProficiency);
    }

    private void OnEnable()
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        accountActionsAllowed = false;
        ApplyAccountActionsVisibility();
        RefreshGameplayToggles();
#else
        lang = PlayerPrefs.GetInt(UXPref.LANG, 0);
        ResetLanguage(lang);
        RefreshTable();
#endif
    }

    /// <summary>
    /// 页面现在是生成出来的，关闭就是销毁自己（跟 DifficultyBoard / ProficientTable 一致）。
    /// </summary>
    public void Close() => Destroy(gameObject);

    /// <summary>
    /// 战斗里生成这个页面时用：不给账号操作入口。
    /// 置标志而不是只改按钮——Instantiate 之后 Start() 当帧稍后才跑，
    /// 它会按 accountActionsAllowed 再回填一次，所以两边都要管。
    /// </summary>
    public void DisableAccountActions()
    {
        accountActionsAllowed = false;
        ApplyAccountActionsVisibility();
    }

    /// <summary>
    /// 有 accountActionsRoot 就整块（标题 + 两个按钮）隐藏；
    /// 没连上时退回到只管两个按钮，标题会留着。
    /// </summary>
    private void ApplyAccountActionsVisibility()
    {
        if (accountActionsRoot != null)
        {
            accountActionsRoot.SetActive(accountActionsAllowed);
            return;
        }
        if (uploadAccountButton != null) uploadAccountButton.gameObject.SetActive(accountActionsAllowed);
        if (deleteAccountButton != null) deleteAccountButton.gameObject.SetActive(accountActionsAllowed);
    }

    public void SetBGMVolume(float linear)
    {
        float dB = linear <= 0 ? -80f : 20f * Mathf.Log10(linear);
        Debug.Log(dB);
        GameAudioMixer.SetVolumeDb(UXPref.BGM_PARAM, dB);
        PlayerPrefs.SetFloat(UXPref.BGM_PARAM, linear);
    }

    public void SetSEVolume(float linear)
    {
        float dB = linear <= 0 ? -80f : 20f * Mathf.Log10(linear);
        Debug.Log(dB);
        GameAudioMixer.SetVolumeDb(UXPref.SE_PARAM, dB);
        PlayerPrefs.SetFloat(UXPref.SE_PARAM, linear);
    }
    public void SetSkipRepeatPlot(bool on) => GameOptions.SkipRepeatPlot = on;

    public void SetNoBattleEffects(bool on) => GameOptions.NoBattleEffects = on;

    public void SetNoBattleEmotion(bool on) => GameOptions.NoBattleEmotion = on;

    public void SetNoPauseInspect(bool on) => GameOptions.NoPauseInspect = on;

    public void SetDefaultDoubleSpeed(bool on) => GameOptions.DefaultDoubleSpeed = on;

    /// <summary>
    /// 挑战选项：战斗时不使用本能 / 熟练度加成。
    /// 只写设置值，不碰 GameOptions 的本关快照——战斗中拨动它们不该影响正在打的这一关。
    /// </summary>
    public void SetNoInstinct(bool on) => GameOptions.NoInstinct = on;

    public void SetNoProficiency(bool on) => GameOptions.NoProficiency = on;

    private void RefreshTable()
    {
        bgmSlider.value = PlayerPrefs.GetFloat(UXPref.BGM_PARAM, 1);
        seSlider.value = PlayerPrefs.GetFloat(UXPref.SE_PARAM, 1);
        SetBGMVolume(bgmSlider.value);
        SetSEVolume(seSlider.value);
        RefreshGameplayToggles();
    }

    private void RefreshGameplayToggles()
    {
        // SetIsOnWithoutNotify：回填勾选状态不该反过来再写一次 PlayerPrefs。
        GameOptions.Refresh();
        if (skipRepeatPlotToggle != null)
            skipRepeatPlotToggle.SetIsOnWithoutNotify(GameOptions.SkipRepeatPlot);
        if (noBattleEffectsToggle != null)
            noBattleEffectsToggle.SetIsOnWithoutNotify(GameOptions.NoBattleEffects);
        if (noBattleEmotionToggle != null)
            noBattleEmotionToggle.SetIsOnWithoutNotify(GameOptions.NoBattleEmotion);
        if (noPauseInspectToggle != null)
            noPauseInspectToggle.SetIsOnWithoutNotify(GameOptions.NoPauseInspect);
        if (defaultDoubleSpeedToggle != null)
            defaultDoubleSpeedToggle.SetIsOnWithoutNotify(GameOptions.DefaultDoubleSpeed);
        if (noInstinctToggle != null)
            noInstinctToggle.SetIsOnWithoutNotify(GameOptions.NoInstinct);
        if (noProficiencyToggle != null)
            noProficiencyToggle.SetIsOnWithoutNotify(GameOptions.NoProficiency);
    }
    public void ResetLanguage(int L)
    {
        var locales = LocalizationSettings.AvailableLocales.Locales;
        // 语种数量比按钮少、或 PlayerPrefs 里存着旧版本的下标时，越界就当没切。
        if (locales == null || L < 0 || L >= locales.Count) return;
        lang = L;
        PlayerPrefs.SetInt(UXPref.LANG, lang);
        LocalizationSettings.SelectedLocale = locales[L];
    }

    private void OpenUploadAccountPage()
    {
        bool hasOnlinePid = UserInfoLocalStore.TryLoad(out UserInfoLocalData user)
            && UserInfoLocalStore.HasOnlinePid(user);
        string path = hasOnlinePid ? UploadAccountPagePath : LoginCheckPagePath;
        GameObject prefab = Resources.Load<GameObject>(path);
        if (prefab == null)
        {
            Debug.LogError($"[MMOption] Missing page prefab: {path}");
            return;
        }

        GameObject obj = Instantiate(prefab);
        if (!hasOnlinePid)
        {
            UserLoginCheckPage page = obj.GetComponent<UserLoginCheckPage>();
            if (page != null) page.StayForAccountChoice();
        }
    }

    private void OpenDeleteAccountPage()
    {
        GameObject prefab = Resources.Load<GameObject>(DeleteAccountPagePath);
        if (prefab == null)
        {
            Debug.LogError($"[MMOption] Missing page prefab: {DeleteAccountPagePath}");
            return;
        }
        Instantiate(prefab);
    }
}
