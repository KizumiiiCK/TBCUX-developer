using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class IndexViewer : MonoBehaviour
{
    private struct IconPayload
    {
        public Sprite Sprite;
        public string NameCode;
        public string DescriptionCode;
        public int Probability;
        public int Duration;
        public int Intensity;
        public int Radius;
        public int Scope;
    }

    private const string IconUnitPrefabPath = "UI/IconUnit";

    [SerializeField] private Transform TraitsList;
    [SerializeField] private Transform SubTraitsList;
    [SerializeField] private Transform CareerList;
    [SerializeField] private Transform IconList;
    [SerializeField] private TMP_Text DetailsText;
    [SerializeField] private ScrollRect IconScrollRect;
    /// <summary>被本能覆盖过的属性/图标会套上这个材质（Materials/Color/Shine.mat）。不填就只是没特效。</summary>
    [SerializeField] private Material TalentShineMaterial;
    private int tresureCount = 0;
    private GameObject iconUnitPrefab;
    /// <summary>本次展示里，哪些图标是本能给的。存的是 nameCode，和生成 payload 时用的完全一致。</summary>
    private readonly HashSet<string> talentHighlights = new HashSet<string>();

    public void ShowCharacterDetails(CharacterData cd, bool consider_treasure, int level, TalentData talent = null)
    {
        if (cd == null) return;

        CollectTalentHighlights(talent);
        ApplyTraitGroups(cd, talent);
        SetDetailedText(cd, consider_treasure, level);
        ShowEAIcons(cd);
    }

    /// <summary>
    /// 把本能里填了的条目折算成 nameCode 攒成一张表，供下面逐个图标查。
    /// 只认本能资源自己写了什么，不比较原角色有没有——本能填了就算它覆盖过。
    /// </summary>
    private void CollectTalentHighlights(TalentData talent)
    {
        talentHighlights.Clear();
        if (talent == null) return;

        if (talent.DRE != null)
        {
            if (talent.DRE.massiveDamage) talentHighlights.Add("N:dre:m");
            if (talent.DRE.insaneDamage) talentHighlights.Add("N:dre:i");
            if (talent.DRE.tough) talentHighlights.Add("N:dre:t");
            if (talent.DRE.aegis) talentHighlights.Add("N:dre:a");
            if (talent.DRE.strongAgainst) talentHighlights.Add("N:dre:s");
        }
        if (talent.againstCareer != null)
        {
            if (talent.againstCareer.AggainstWarrior) talentHighlights.Add("N:ac:1");
            if (talent.againstCareer.AggainstDeffender) talentHighlights.Add("N:ac:2");
            if (talent.againstCareer.AggainstMagician) talentHighlights.Add("N:ac:3");
            if (talent.againstCareer.AggainstSupporter) talentHighlights.Add("N:ac:4");
            if (talent.againstCareer.AggainstPractician) talentHighlights.Add("N:ac:5");
        }
        if (talent.characterEffects != null)
            foreach (var e in talent.characterEffects)
                if (e != null) talentHighlights.Add($"N:e:{GetEnumNumericId(e.name)}");
        if (talent.abilities != null)
            foreach (var a in talent.abilities)
                if (a != null) talentHighlights.Add($"N:a:{GetEnumNumericId(a.name)}");
        if (talent.atkTypeResis != null)
            foreach (var r in talent.atkTypeResis)
                if (r != null) talentHighlights.Add($"N:ra:{GetEnumNumericId(r.type)}");
        if (talent.effectResistances != null)
            foreach (var r in talent.effectResistances)
                if (r != null) talentHighlights.Add($"N:re:{GetEnumNumericId(r.name)}");
    }

    public void ShowEAIcons(CharacterData cd)
    {
        var payloads = new List<IconPayload>();

        if (cd.isEliteUnit)
        {
            payloads.Add(NewPayloadByCode("N:s", "D:s"));
        }
        if (cd.DRE.massiveDamage)
        {
            payloads.Add(NewPayloadByCode("N:dre:m", "D:dre:m"));
        }
        if (cd.DRE.insaneDamage)
        {
            payloads.Add(NewPayloadByCode("N:dre:i", "D:dre:i"));
        }
        if (cd.DRE.tough)
        {
            payloads.Add(NewPayloadByCode("N:dre:t", "D:dre:t"));
        }
        if (cd.DRE.aegis)
        {
            payloads.Add(NewPayloadByCode("N:dre:a", "D:dre:a"));
        }
        if (cd.DRE.strongAgainst)
        {
            payloads.Add(NewPayloadByCode("N:dre:s", "D:dre:s"));
        }
        if (cd.againstCareer.AggainstWarrior)
        {
            payloads.Add(NewPayloadByCode("N:ac:1", "D:ac:1"));
        }
        if (cd.againstCareer.AggainstDeffender)
        {
            payloads.Add(NewPayloadByCode("N:ac:2", "D:ac:2"));
        }
        if (cd.againstCareer.AggainstMagician)
        {
            payloads.Add(NewPayloadByCode("N:ac:3", "D:ac:3"));
        }
        if (cd.againstCareer.AggainstSupporter)
        {
            payloads.Add(NewPayloadByCode("N:ac:4", "D:ac:4"));
        }
        if (cd.againstCareer.AggainstPractician)
        {
            payloads.Add(NewPayloadByCode("N:ac:5", "D:ac:5"));
        }

        if (cd.characterEffects != null)
        {
            for (int i = 0; i < cd.characterEffects.Length; i++)
            {
                try
                {
                    int ibenum = GetEnumNumericId(cd.characterEffects[i].name);
                    payloads.Add(NewPayloadByCode(
                        $"N:e:{ibenum}",
                        $"D:e:{ibenum}",
                        cd.characterEffects[i].probability,
                        cd.characterEffects[i].duration,
                        cd.characterEffects[i].intensity
                    ));
                }
                catch { Debug.Log($"Setup effect slot {i} error!"); }
            }
        }

        if (cd.abilities != null)
        {
            for (int i = 0; i < cd.abilities.Length; i++)
            {
                try
                {
                    int ibenum = GetEnumNumericId(cd.abilities[i].name);
                    payloads.Add(NewPayloadByCode(
                        $"N:a:{ibenum}",
                        $"D:a:{ibenum}",
                        cd.abilities[i].probability,
                        cd.abilities[i].duration,
                        cd.abilities[i].intensity,
                        cd.abilities[i].radius,
                        cd.abilities[i].scope
                    ));
                }
                catch { Debug.Log($"Setup ability slot {i} error!"); }
            }
        }

        if (cd.atkTypeResis != null)
        {
            for (int i = 0; i < cd.atkTypeResis.Length; i++)
            {
                try
                {
                    int ibenum = GetEnumNumericId(cd.atkTypeResis[i].type);
                    payloads.Add(NewPayloadByCode(
                        $"N:ra:{ibenum}",
                        $"D:ra:{ibenum}",
                        cd.atkTypeResis[i].intensity
                    ));
                }
                catch { Debug.Log($"Setup atk type slot {i} error!"); }
            }
        }

        if (cd.effectResistances != null)
        {
            for (int i = 0; i < cd.effectResistances.Length; i++)
            {
                try
                {
                    int ibenum = GetEnumNumericId(cd.effectResistances[i].name);
                    payloads.Add(NewPayloadByCode(
                        $"N:re:{ibenum}",
                        $"D:re:{ibenum}",
                        cd.effectResistances[i].probability
                    ));
                }
                catch { Debug.Log($"Setup eff res slot {i} error!"); }
            }
        }

        RebuildIconUnits(payloads.Count);
        // 预制体缺失时 RebuildIconUnits 会提前返回，槽位可能不够；不夹一下会直接 GetChild 越界。
        int slots = IconList == null ? 0 : Mathf.Min(payloads.Count, IconList.childCount);
        for (int i = 0; i < slots; i++)
        {
            var item = IconList.GetChild(i);
            var image = item.GetComponent<Image>();
            var iconButton = item.GetComponent<IconButton>();
            if (image != null)
            {
                image.sprite = payloads[i].Sprite;
                // 图标单位是复用的，每次都要显式设一遍，否则上一个角色的特效会留在槽位上
                SetTalentShine(image, talentHighlights.Contains(payloads[i].NameCode));
            }
            if (iconButton != null)
            {
                iconButton.SetDescriptionInfo(
                    payloads[i].NameCode,
                    payloads[i].DescriptionCode,
                    payloads[i].Probability,
                    payloads[i].Duration,
                    payloads[i].Intensity,
                    payloads[i].Radius,
                    payloads[i].Scope
                );
            }
        }

        RefreshIconScrollContent(payloads.Count);
    }

    public void SetDetailedText(CharacterData cd, bool consider_treasure, int level=1)
    {
        if (DetailsText == null) return;
        if(level<1)level = 1;
        tresureCount = consider_treasure?RewardingSystem.GetAmount(RewardName.WorldTreasures):0;
        float bonus = (1 + 1.5f * (tresureCount / 150f)) * Character.GetLevelStatMultiplier(level);
        int atk_length = cd.atkInfos != null ? cd.atkInfos.Length : 0;
        DetailsText.text = 
            $"HP:         <color=#00FFFF>{(int)(cd.Health*bonus)}</color>   " +
            $"(KB  <color=#00AFFF>{cd.KB}</color>)\r\n" +
            $"ATK:   (<color=#FF3030>{(cd.areaATK?"AREA":"SINGLE")}</color>)" +
            $"    {atk_length} HITs\r\n";
        for (int i = 0; i < atk_length; i++)
        {
            if (atk_length > 5 && i == 3)
            {
                DetailsText.text += "                ...\r\n";
                continue;
            }
            if (atk_length > 5 && i > 4) break;
            DetailsText.text += $"                " +
                $"<color=#FF3030>{(int)(cd.atkInfos[i].ATK*bonus)}</color>  " +
                $"r=(<color=yellow>{cd.atkInfos[i].ATKRange.x}</color>,  <color=yellow>{cd.atkInfos[i].ATKRange.y}</color>)"+
                "/\r\n";
        }
        DetailsText.text+=
            $"                -- (<color=yellow>{cd.atkDuration - cd.atkInfos[atk_length-1].frame}</color>f)\r\n"+
            $"RANGE:  <color=yellow>{cd.DetectionRange}</color>\r\n" +
            $"RLD:         <color=#75FF85>{cd.Reload}f</color>\r\n" +
            $"SPD:         <color=#75FF85>{cd.Speed}</color>\r\n" +
            $"COST:    <color=#FCBA01>{cd.Cost}$</color>\r\n" +
            $"CD:          <color=#75FF85>{cd.Cooldown}f</color>";
    }

    private void ApplyTraitGroups(CharacterData cd, TalentData talent)
    {
        ApplyTraits(TraitsList, new[]
        {
            cd.traits.Red, cd.traits.Flt, cd.traits.Blk, cd.traits.Mtl, cd.traits.Ang,
            cd.traits.Aln, cd.traits.Z, cd.traits.Re, cd.traits.Aku, cd.traits.None
        }, talent?.traits == null ? null : new[]
        {
            talent.traits.Red, talent.traits.Flt, talent.traits.Blk, talent.traits.Mtl, talent.traits.Ang,
            talent.traits.Aln, talent.traits.Z, talent.traits.Re, talent.traits.Aku, talent.traits.None
        });

        ApplyTraits(SubTraitsList, new[]
        {
            cd.subtraits.Starred, cd.subtraits.Colossus, cd.subtraits.Behemoth, cd.subtraits.Sage
        }, talent?.subtraits == null ? null : new[]
        {
            talent.subtraits.Starred, talent.subtraits.Colossus, talent.subtraits.Behemoth, talent.subtraits.Sage
        });

        ApplyTraits(CareerList, new[]
        {
            cd.career.Warrior, cd.career.Deffender, cd.career.Magician, cd.career.Supporter, cd.career.Practician
        }, talent?.career == null ? null : new[]
        {
            talent.career.Warrior, talent.career.Deffender, talent.career.Magician,
            talent.career.Supporter, talent.career.Practician
        });
    }

    private void ApplyTraits(Transform listRoot, bool[] states, bool[] fromTalent = null)
    {
        if (listRoot == null || states == null) return;
        int count = Mathf.Min(listRoot.childCount, states.Length);
        for (int i = 0; i < count; i++)
        {
            var image = listRoot.GetChild(i).GetComponent<Image>();
            LightUpTrait(image, states[i]);
            SetTalentShine(image, fromTalent != null && i < fromTalent.Length && fromTalent[i]);
        }
    }

    /// <summary>
    /// 挂上或摘掉本能闪光。图标槽位是复用的，所以每次刷新都必须对每个可见槽位显式调一次，
    /// 否则换到没有本能的角色时，上一个角色留下的材质会继续闪。
    ///
    /// 注意 Image.material 的 getter 在没设材质时返回的是 Canvas 默认材质，**不是 null**，
    /// 所以不能拿 null 去比对。摘除时只认「当前确实挂着闪光材质」这一种情况：
    /// 既避免了每帧刷新都把材质置脏，也不会误伤预制体上本来就配了别的材质的图标。
    /// </summary>
    private void SetTalentShine(Image image, bool shine)
    {
        if (image == null || TalentShineMaterial == null) return;
        bool hasShine = image.material == TalentShineMaterial;
        if (shine == hasShine) return;
        image.material = shine ? TalentShineMaterial : null;
    }

    private IconPayload NewPayload(
        Sprite sprite,
        string nameCode,
        string descriptionCode,
        int probability = 0,
        int duration = 0,
        int intensity = 0,
        int radius = 0,
        int scope = 0)
    {
        return new IconPayload
        {
            Sprite = sprite,
            NameCode = nameCode,
            DescriptionCode = descriptionCode,
            Probability = probability,
            Duration = duration,
            Intensity = intensity,
            Radius = radius,
            Scope = scope
        };
    }
    private IconPayload NewPayloadByCode(
        string nameCode,
        string descriptionCode,
        int probability = 0,
        int duration = 0,
        int intensity = 0,
        int radius = 0,
        int scope = 0)
    {
        return NewPayload(
            EAIconResolver.LoadByNameCode(nameCode),
            nameCode,
            descriptionCode,
            probability,
            duration,
            intensity,
            radius,
            scope);
    }

    private void RebuildIconUnits(int requiredCount)
    {
        if (IconList == null) return;
        if (requiredCount < 0) requiredCount = 0;

        for (int i = 0; i < IconList.childCount; i++)
        {
            IconList.GetChild(i).gameObject.SetActive(i < requiredCount);
        }

        if (requiredCount == 0) return;

        if (iconUnitPrefab == null)
        {
            iconUnitPrefab = Resources.Load<GameObject>(IconUnitPrefabPath);
        }
        if (iconUnitPrefab == null)
        {
            Debug.LogError($"[IndexViewer] Missing icon unit prefab at Resources/{IconUnitPrefabPath}");
            return;
        }

        while (IconList.childCount < requiredCount)
        {
            var go = Instantiate(iconUnitPrefab, IconList, false);
            go.SetActive(true);
        }

        EnsureIconListHorizontalLayout();
    }

    private void EnsureIconListHorizontalLayout()
    {
        if (IconList == null) return;
        var contentRect = IconList as RectTransform;
        if (contentRect == null) return;

        if (IconScrollRect == null) IconScrollRect = contentRect.GetComponentInParent<ScrollRect>();
        if (IconScrollRect != null)
        {
            if (IconScrollRect.content != contentRect) IconScrollRect.content = contentRect;
            IconScrollRect.horizontal = true;
            IconScrollRect.vertical = false;
        }

        var horizontal = contentRect.GetComponent<HorizontalLayoutGroup>();
        if (horizontal != null)
        {
            horizontal.childAlignment = TextAnchor.MiddleLeft;
            horizontal.childForceExpandWidth = false;
            horizontal.childForceExpandHeight = false;
        }

        var fitter = contentRect.GetComponent<ContentSizeFitter>();
        if (fitter != null)
        {
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        }
    }

    private void RefreshIconScrollContent(int iconCount)
    {
        if (IconList == null) return;
        var contentRect = IconList as RectTransform;
        if (contentRect == null) return;

        EnsureIconListHorizontalLayout();

        float iconWidth = 0f;
        float iconHeight = 0f;
        if (IconList.childCount > 0)
        {
            var first = IconList.GetChild(0) as RectTransform;
            if (first != null)
            {
                iconWidth = Mathf.Max(iconWidth, LayoutUtility.GetPreferredWidth(first));
                iconHeight = Mathf.Max(iconHeight, LayoutUtility.GetPreferredHeight(first));
                if (iconWidth <= 0f) iconWidth = Mathf.Max(iconWidth, first.rect.width);
                if (iconHeight <= 0f) iconHeight = Mathf.Max(iconHeight, first.rect.height);
                if (iconWidth <= 0f) iconWidth = Mathf.Max(iconWidth, first.sizeDelta.x);
                if (iconHeight <= 0f) iconHeight = Mathf.Max(iconHeight, first.sizeDelta.y);
            }
        }

        if (iconWidth <= 0f || iconHeight <= 0f)
        {
            if (iconUnitPrefab == null) iconUnitPrefab = Resources.Load<GameObject>(IconUnitPrefabPath);
            if (iconUnitPrefab != null)
            {
                var prefabRect = iconUnitPrefab.GetComponent<RectTransform>();
                if (prefabRect != null)
                {
                    if (iconWidth <= 0f) iconWidth = Mathf.Max(prefabRect.rect.width, prefabRect.sizeDelta.x);
                    if (iconHeight <= 0f) iconHeight = Mathf.Max(prefabRect.rect.height, prefabRect.sizeDelta.y);
                }
            }
        }

        if (iconWidth <= 0f) iconWidth = 64f;
        if (iconHeight <= 0f) iconHeight = 64f;

        float spacing = 0f;
        RectOffset padding = null;
        var horizontal = contentRect.GetComponent<HorizontalLayoutGroup>();
        if (horizontal != null)
        {
            spacing = horizontal.spacing;
            padding = horizontal.padding;
        }

        float width = iconCount > 0
            ? iconCount * iconWidth + Mathf.Max(0, iconCount - 1) * spacing + (padding != null ? padding.left + padding.right : 0)
            : 0f;
        float height = iconHeight + (padding != null ? padding.top + padding.bottom : 0);

        if (IconScrollRect != null && IconScrollRect.viewport != null)
        {
            width = Mathf.Max(width, IconScrollRect.viewport.rect.width);
            height = Mathf.Max(height, IconScrollRect.viewport.rect.height);
        }

        contentRect.sizeDelta = new Vector2(width, height);
        LayoutRebuilder.ForceRebuildLayoutImmediate(contentRect);
        if (IconScrollRect != null)
        {
            IconScrollRect.horizontalNormalizedPosition = 0f;
        }
    }

    private void LightUpTrait(Image source_img, bool lightup)
    {
        if (source_img == null) return;
        if (lightup) { source_img.color = Color.white; }
        else { source_img.color = new Color(0.4f, 0.4f, 0.4f, 1); }
    }

    private static int GetEnumNumericId<TEnum>(TEnum value) where TEnum : Enum
    {
        return Convert.ToInt32(value);
    }
}

public static class EAIconResolver
{
    private const string RootPath = "EAIcons/";
    /// <summary>Traits / SubTraits / Career 三组图标在子目录里。</summary>
    private const string TraitsPath = "EAIcons/traits/";
    private const string FallbackPath = "EAIcons/null";
    private static readonly Dictionary<string, Sprite> cache = new Dictionary<string, Sprite>();
    /// <summary>
    /// 已知没有图的路径。
    ///
    /// <para>
    /// 不能把 null 存进 <see cref="cache"/>：<see cref="LoadSpriteOrFallback"/> 对缓存里的 null
    /// 会当成未缓存处理，重新 Load 失败后把问号占位图写进同一个 key，
    /// 那之后 <see cref="TryLoadByNameCode"/> 就会拿到一个非 null 的问号图，彻底失效。
    /// </para>
    /// </summary>
    private static readonly HashSet<string> knownMissing = new HashSet<string>();
    private static Sprite fallbackSprite;

    public static Sprite LoadByNameCode(string nameCode)
    {
        string iconPath = NameCodeToPath(nameCode);
        return LoadSpriteOrFallback(iconPath);
    }

    /// <summary>
    /// 按 nameCode 取图，<b>取不到就返回 null</b>（而不是问号占位图）。
    ///
    /// <para>
    /// 给过滤面板用：面板要根据「有没有图」决定要不要生成这个按钮，
    /// 而 <see cref="LoadByNameCode"/> 永远不返回 null，没办法区分。
    /// 生成一排长得一模一样的问号按钮，玩家根本没法用。
    /// </para>
    /// </summary>
    public static Sprite TryLoadByNameCode(string nameCode)
    {
        string iconPath = NameCodeToPath(nameCode);
        if (string.IsNullOrEmpty(iconPath) || iconPath == FallbackPath) return null;
        if (knownMissing.Contains(iconPath)) return null;
        if (cache.TryGetValue(iconPath, out var cached) && cached != null) return cached;

        Sprite sprite = Resources.Load<Sprite>(iconPath);
        // 缺图是常态（有十几个枚举值没配图），记下来免得反复走 Resources.Load 的失败路径。
        if (sprite == null) { knownMissing.Add(iconPath); return null; }
        cache[iconPath] = sprite;
        return sprite;
    }

    public static Sprite LoadSpriteOrFallback(string iconPath)
    {
        if (string.IsNullOrEmpty(iconPath))
        {
            return GetFallback();
        }
        if (cache.TryGetValue(iconPath, out var cached) && cached != null)
        {
            return cached;
        }
        Sprite sprite = Resources.Load<Sprite>(iconPath);
        if (sprite == null)
        {
            sprite = GetFallback();
        }
        cache[iconPath] = sprite;
        return sprite;
    }

    private static Sprite GetFallback()
    {
        if (fallbackSprite == null)
        {
            fallbackSprite = Resources.Load<Sprite>(FallbackPath);
        }
        return fallbackSprite;
    }

    private static string NameCodeToPath(string nameCode)
    {
        if (string.IsNullOrEmpty(nameCode)) return FallbackPath;
        if (nameCode == "N:s") return RootPath + "s";

        string[] parts = nameCode.Split(':');
        if (parts.Length != 3 || parts[0] != "N") return FallbackPath;

        string kind = parts[1];
        string id = parts[2];
        if (string.IsNullOrEmpty(id)) return FallbackPath;

        return kind switch
        {
            "e" => RootPath + "e-" + id,
            "a" => RootPath + "a-" + id,
            "ra" => RootPath + "ra-" + id,
            "re" => RootPath + "re-" + id,
            "dre" => RootPath + "dre-" + id,
            "ac" => RootPath + "ac-" + id,
            // 下面四种是过滤面板用的。角色详情页里 Traits / SubTraits / Career
            // 是预制体里的固定子物体（图在 Inspector 上配好），用不到这条路；
            // 过滤器的「已选条件标签条」要按 code 反查图，所以得有。
            "t" => TraitsPath + "t-" + id,
            "st" => TraitsPath + "st-" + id,
            "ste" => TraitsPath + "st-e-" + id,
            "c" => TraitsPath + "c-" + id,
            _ => FallbackPath
        };
    }
}
