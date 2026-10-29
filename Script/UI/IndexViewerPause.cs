using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class IndexViewerPause : MonoBehaviour
{
    private const string CatDataPathFormat = "Units/Cat Units/{0}/{1}/{2}/data";
    private const string EnemyDataPathFormat = "Units/Enemy Units/{0}/data";
    private const string CatIconPathFormat = "Units/Cat Units/{0}/{1}/{2}/icon_deploy";
    private const string EnemyIconPathFormat = "Units/Enemy Units/{0}/enemy_icon";

    [Header("Basic Info")]
    [SerializeField] private Image portraitImage;
    [SerializeField] private TMP_Text nameText;
    [SerializeField] private TMP_Text healthText;
    [SerializeField] private Image healthFillImage;

    [Header("KB Split Marks")]
    [SerializeField] private RectTransform kbMarkerRoot;
    [SerializeField] private Image kbMarkerTemplate;
    [SerializeField] private float kbMarkerHeight = 14f;
    [SerializeField] private float kbMarkerWidth = 2f;
    [SerializeField] private Color kbMarkerColor = new Color(1f, 1f, 1f, 0.85f);

    [Header("Embedded Viewer")]
    [SerializeField] private IndexViewer indexViewer;

    private readonly List<Image> kbMarkersPool = new List<Image>();
    private readonly Dictionary<string, CharacterData> characterDataCache = new Dictionary<string, CharacterData>();
    private readonly Dictionary<string, Sprite> portraitCache = new Dictionary<string, Sprite>();
    private Character currentCharacter;
    private CharacterData currentData;
    private int nameRequestToken;

    private void Awake()
    {
        TryAutoAssignReferences();
        InitializeMarkerTemplate();
    }

    private void Update()
    {
        if (currentCharacter == null) return;
        if (currentCharacter.gameObject == null || !currentCharacter.gameObject.activeInHierarchy)
        {
            HidePanel();
            return;
        }

        RefreshHealthOnly();
    }

    public void ShowCharacter(Character character)
    {
        if (character == null)
        {
            HidePanel();
            return;
        }

        currentCharacter = character;
        bool hostIsCat = character.IsCat();
        bool assetIsCat = hostIsCat != character.IsOppositeUnit;
        string code = character.NameCode;
        if (!string.IsNullOrEmpty(code) && code[0] == CharacterPlacer.OppositePrefix)
            code = code.Substring(1);
        if (string.IsNullOrEmpty(code))
        {
            HidePanel();
            return;
        }

        currentData = ApplyTalentForDisplay(LoadCharacterData(code, assetIsCat), character, code);
        if (currentData == null)
        {
            HidePanel();
            return;
        }

        gameObject.SetActive(true);
        RefreshPortrait(code, assetIsCat, !hostIsCat);
        RefreshLocalizedName(code);
        RefreshHealthOnly();
        RefreshKbMarkers(Mathf.Max(0, character.KB));

        if (indexViewer != null)
        {
            indexViewer.ShowCharacterDetails(currentData, false, 1);
        }
    }

    /// <summary>
    /// 本能是在出战时就叠进单位数据里的（UnitDeployer.ApplyTalent），但这个面板是照角色编号
    /// 重新读一份基础资源，不补这一步就会漏掉本能追加的属性和能力，显示出来的成分和场上的单位对不上。
    ///
    /// 判定只认 Character.HasTalent：它由 UnitDeployer 在生成时打上、变身时由 PassiveForm 传给新形态，
    /// 没走过出战流程的基地、弹体、敌方和 opposite 单位天然是 false，走原路径即可。
    /// 不能改读存档——CharacterUpgradeSave.GetDetails 碰到不认识的 id 会直接建一条并写回存档。
    ///
    /// 传进来的是 Addressables 缓存里的资源本体（characterDataCache 还长期握着它），
    /// 绝不能就地叠，必须先 Clone。
    ///
    /// 只叠数据、不传 talent 给 IndexViewer：战斗中不需要标出哪几项是本能给的。
    /// </summary>
    private CharacterData ApplyTalentForDisplay(CharacterData baseData, Character character, string code)
    {
        if (baseData == null || character == null || !character.HasTalent) return baseData;
        if (!TalentData.CanApplyToForm(code)) return baseData;
        TalentData talent = TalentData.Load(code);
        if (talent == null) return baseData;
        CharacterData merged = baseData.Clone();
        talent.ApplyTo(merged);
        return merged;
    }

    public void HidePanel()
    {
        currentCharacter = null;
        currentData = null;
        HideAllKbMarkers();
        if (gameObject.activeSelf) gameObject.SetActive(false);
    }

    private void RefreshPortrait(string code, bool assetIsCat, bool enemyFacing)
    {
        if (portraitImage == null) return;

        // 被检视的单位已在场上，资源由 BattlePrewarm 预热过，同步读取通常命中缓存；
        // 未命中时（例如敌人图标未随单位一起预热）走异步补拉，避免出现空图。
        // 敌方槽位（含猫当敌）只读 enemy_icon；我方槽位才读 icon_deploy。
        string address = ResolvePortraitAddress(code, assetIsCat, enemyFacing);
        Sprite portrait = LoadPortrait(code, assetIsCat, enemyFacing);
        if (portrait != null) portraitImage.sprite = portrait;
        else
        {
            AsyncIconLoader.Instance.Load(portraitImage.gameObject, address,
                sprite => { if (portraitImage != null && sprite != null) portraitImage.sprite = sprite; });
        }

        RectTransform rt = portraitImage.rectTransform;
        if (rt != null)
        {
            rt.sizeDelta = assetIsCat ? new Vector2(128f, 100f) : new Vector2(128f, 128f);
        }
    }

    private static string ResolvePortraitAddress(string code, bool assetIsCat, bool enemyFacing)
    {
        if (assetIsCat && code.Length >= 5)
        {
            if (enemyFacing)
                return $"Units/Cat Units/{code[0]}/{code.Substring(1, 3)}/{code[4]}/enemy_icon";
            return string.Format(CatIconPathFormat, code[0], code.Substring(1, 3), code[4]);
        }
        return string.Format(EnemyIconPathFormat, code);
    }

    private void RefreshLocalizedName(string code)
    {
        if (nameText == null)
        {
            return;
        }

        nameRequestToken++;
        int token = nameRequestToken;
        nameText.text = code;
        LocalizationHelper.GetLocalizedText(UXPref.Localized_UnitNames, code, localizedText =>
        {
            if (token != nameRequestToken || nameText == null) return;
            nameText.text = string.IsNullOrEmpty(localizedText) ? code : localizedText;
        });
    }

    private void RefreshHealthOnly()
    {
        if (currentCharacter == null) return;

        float hp = Mathf.Max(0f, currentCharacter.GetHealth());
        float maxHp = Mathf.Max(1f, currentCharacter.GetMaxHealth());
        if (healthText != null)
        {
            healthText.text = $"{Mathf.CeilToInt(hp)} / {Mathf.CeilToInt(maxHp)}";
        }

        if (healthFillImage != null)
        {
            healthFillImage.fillAmount = Mathf.Clamp01(hp / maxHp);
        }
    }

    private void RefreshKbMarkers(int kbCount)
    {
        if (kbMarkerRoot == null || kbCount < 2 || kbCount > 25)
        {
            HideAllKbMarkers();
            return;
        }

        int markerCount = kbCount - 1;
        EnsureMarkerPool(markerCount);
        float width = kbMarkerRoot.rect.width;
        if (width <= 0f && healthFillImage != null) width = healthFillImage.rectTransform.rect.width;
        if (width <= 0f) width = 200f;

        for (int i = 0; i < kbMarkersPool.Count; i++)
        {
            Image marker = kbMarkersPool[i];
            if (marker == null) continue;

            bool active = i < markerCount;
            marker.gameObject.SetActive(active);
            if (!active) continue;

            RectTransform rt = marker.rectTransform;
            rt.anchorMin = new Vector2(0f, 0.5f);
            rt.anchorMax = new Vector2(0f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            float x = width * (i + 1) / kbCount;
            rt.anchoredPosition = new Vector2(x, 0f);
            rt.sizeDelta = new Vector2(kbMarkerWidth, kbMarkerHeight);
            marker.color = kbMarkerColor;
        }
    }

    private void HideAllKbMarkers()
    {
        for (int i = 0; i < kbMarkersPool.Count; i++)
        {
            if (kbMarkersPool[i] != null) kbMarkersPool[i].gameObject.SetActive(false);
        }
    }

    private void EnsureMarkerPool(int count)
    {
        InitializeMarkerTemplate();
        if (kbMarkerTemplate == null || kbMarkerRoot == null) return;

        while (kbMarkersPool.Count < count)
        {
            Image marker = Instantiate(kbMarkerTemplate, kbMarkerRoot, false);
            marker.gameObject.SetActive(false);
            kbMarkersPool.Add(marker);
        }
    }

    private void InitializeMarkerTemplate()
    {
        if (kbMarkerRoot == null && healthFillImage != null)
        {
            kbMarkerRoot = healthFillImage.rectTransform;
        }

        if (kbMarkerTemplate != null) return;
        if (kbMarkerRoot == null) return;

        GameObject templateGo = new GameObject("KBMarkerTemplate");
        templateGo.transform.SetParent(kbMarkerRoot, false);
        kbMarkerTemplate = templateGo.AddComponent<Image>();
        kbMarkerTemplate.color = kbMarkerColor;
        kbMarkerTemplate.raycastTarget = false;
        kbMarkerTemplate.gameObject.SetActive(false);
    }

    private CharacterData LoadCharacterData(string code, bool isCat)
    {
        string cacheKey = (isCat ? "cat:" : "enemy:") + code;
        if (characterDataCache.TryGetValue(cacheKey, out CharacterData cachedData) && cachedData != null)
        {
            return cachedData;
        }

        CharacterData data = null;
        if (isCat && code.Length >= 5)
        {
            string path = string.Format(CatDataPathFormat, code[0], code.Substring(1, 3), code[4]);
            data = BundledAddressables.LoadSync<CharacterData>(path);
        }
        else if (!isCat)
        {
            string path = string.Format(EnemyDataPathFormat, code);
            data = BundledAddressables.LoadSync<CharacterData>(path);
        }

        characterDataCache[cacheKey] = data;
        return data;
    }

    private Sprite LoadPortrait(string code, bool assetIsCat, bool enemyFacing)
    {
        string cacheKey = (assetIsCat ? "cat:" : "enemy:") + (enemyFacing ? "e:" : "d:") + code;
        if (portraitCache.TryGetValue(cacheKey, out Sprite cached) && cached != null)
        {
            return cached;
        }

        Sprite portrait = BundledAddressables.LoadSync<Sprite>(ResolvePortraitAddress(code, assetIsCat, enemyFacing));
        portraitCache[cacheKey] = portrait;
        return portrait;
    }

    private void TryAutoAssignReferences()
    {
        if (indexViewer == null) indexViewer = GetComponentInChildren<IndexViewer>(true);
        if (portraitImage == null || healthFillImage == null)
        {
            Image[] images = GetComponentsInChildren<Image>(true);
            for (int i = 0; i < images.Length; i++)
            {
                Image img = images[i];
                if (img == null) continue;
                string n = img.gameObject.name.ToLowerInvariant();
                if (portraitImage == null && (n.Contains("portrait") || n.Contains("avatar") || n.Contains("head")))
                {
                    portraitImage = img;
                    continue;
                }
                if (healthFillImage == null && n.Contains("fill"))
                {
                    healthFillImage = img;
                }
            }
        }

        if (nameText == null || healthText == null)
        {
            TMP_Text[] texts = GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                TMP_Text t = texts[i];
                if (t == null) continue;
                string n = t.gameObject.name.ToLowerInvariant();
                if (nameText == null && n.Contains("name"))
                {
                    nameText = t;
                    continue;
                }
                if (healthText == null && (n.Contains("hp") || n.Contains("health")))
                {
                    healthText = t;
                }
            }
        }

        if (kbMarkerRoot == null && healthFillImage != null)
        {
            kbMarkerRoot = healthFillImage.rectTransform;
        }
    }
}
