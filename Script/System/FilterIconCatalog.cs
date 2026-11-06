using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Reflection;
using UnityEngine;

/// <summary>
/// 过滤面板上「能力图标」组的成员清单。
///
/// <para>
/// 候选来自三个枚举（<see cref="EffectName"/> / <see cref="AbilityName"/> / <see cref="AttackType"/>）
/// 加上精英、DRE 五项、针对职业五项。用反射枚举而不是手写列表，这样以后加了新能力，
/// 只要配上图标就会自动出现在面板上，不用回来改代码。
/// </para>
///
/// <para>
/// 三道筛子，顺序如下：
/// </para>
/// <list type="number">
/// <item>带 <see cref="EditorBrowsableAttribute"/>(Never) 的枚举值 —— 内部用，不该暴露给玩家。
/// <b>注意</b>这个 attribute 只作用于紧跟其后的第一个成员，不是「往下全部」。</item>
/// <item><see cref="DefaultExclusions"/> 里显式排除的 —— none 之类的空值，以及
/// BaseCharacter / invisible / self* 这些不是「能力」的标记位。</item>
/// <item>没有图标文件的 —— 见 <see cref="EAIconResolver.TryLoadByNameCode"/>。</item>
/// </list>
///
/// <para>
/// 第三道筛子是关键：当前有二十来个枚举值没配图标，不筛掉的话面板上会出现一排
/// 长得一模一样的问号按钮，玩家完全没法用。筛掉之后这件事还是自愈的——
/// 哪天补上图标，对应按钮自动出现。
/// </para>
/// </summary>
public static class FilterIconCatalog
{
    /// <summary>
    /// 默认排除的 nameCode。
    ///
    /// <para>
    /// <c>e:0</c> / <c>a:0</c> / <c>ra:0</c> / <c>re:0</c> 是各枚举的 none，拿来过滤没有意义。
    /// <c>a:500</c>(BaseCharacter) 和 <c>a:999</c>(invisible) 是单位种类标记而不是能力。
    /// <c>a:100</c>~<c>a:103</c>(selfSlow / selfWeaken / selfLacerate / selfDeathmark)
    /// 描述的是「自身被施加了什么」，属于关卡机制的产物，不是角色能力。
    /// </para>
    /// </summary>
    public static readonly string[] DefaultExclusions =
    {
        "N:e:0", "N:a:0", "N:ra:0", "N:re:0",
        "N:a:500", "N:a:999",
        "N:a:100", "N:a:101", "N:a:102", "N:a:103",
    };

    /// <summary>一个分组。面板可以用 <see cref="Label"/> 插分隔标题，也可以忽略它直接平铺。</summary>
    public readonly struct Group
    {
        public readonly string Label;
        public readonly IReadOnlyList<string> Codes;
        public Group(string label, IReadOnlyList<string> codes) { Label = label; Codes = codes; }
    }

    private static List<string> eaCodes;
    private static List<Group> eaGroups;
    private static HashSet<string> extraExclusions;

    /// <summary>
    /// EA 组的全部 nameCode，已按 IndexViewer 的展示顺序排好：
    /// 精英 → DRE → 针对职业 → 效果 → 能力 → 攻击类型抗性 → 效果抗性，组内按枚举数值升序。
    /// </summary>
    public static IReadOnlyList<string> EACodes
    {
        get { EnsureBuilt(); return eaCodes; }
    }

    /// <summary>同 <see cref="EACodes"/>，但保留分组信息。</summary>
    public static IReadOnlyList<Group> EAGroups
    {
        get { EnsureBuilt(); return eaGroups; }
    }

    /// <summary>
    /// 追加排除项（面板上可在 Inspector 里配）。会让已建好的清单失效，下次取时重建。
    /// </summary>
    public static void SetExtraExclusions(IEnumerable<string> codes)
    {
        extraExclusions = null;
        if (codes != null)
        {
            foreach (string c in codes)
            {
                if (string.IsNullOrWhiteSpace(c)) continue;
                (extraExclusions ??= new HashSet<string>(StringComparer.Ordinal)).Add(c.Trim());
            }
        }
        eaCodes = null;
        eaGroups = null;
    }

    /// <summary>图标资源变动后强制重建（编辑器里补图之后用）。</summary>
    public static void Invalidate()
    {
        eaCodes = null;
        eaGroups = null;
    }

    private static void EnsureBuilt()
    {
        if (eaCodes != null) return;

        var groups = new List<Group>(7);
        var all = new List<string>(96);

        AddGroup(groups, all, "elite", new[] { "N:s" });
        AddGroup(groups, all, "dre", new[] { "N:dre:m", "N:dre:i", "N:dre:t", "N:dre:a", "N:dre:s" });
        AddGroup(groups, all, "againstCareer", new[] { "N:ac:1", "N:ac:2", "N:ac:3", "N:ac:4", "N:ac:5" });
        AddGroup(groups, all, "effect", EnumCodes<EffectName>("e"));
        AddGroup(groups, all, "ability", EnumCodes<AbilityName>("a"));
        AddGroup(groups, all, "atkTypeResist", EnumCodes<AttackType>("ra"));
        // 效果抗性和效果共用 EffectName，只是前缀不同。
        AddGroup(groups, all, "effectResist", EnumCodes<EffectName>("re"));

        eaGroups = groups;
        eaCodes = all;
    }

    private static void AddGroup(List<Group> groups, List<string> all, string label, IEnumerable<string> candidates)
    {
        var kept = new List<string>();
        foreach (string code in candidates)
        {
            if (IsExcluded(code)) continue;
            // 没有图标就不生成按钮。放在最后一道是因为它最贵（要走 Resources.Load）。
            if (EAIconResolver.TryLoadByNameCode(code) == null) continue;
            kept.Add(code);
        }
        if (kept.Count == 0) return;
        groups.Add(new Group(label, kept));
        all.AddRange(kept);
    }

    private static bool IsExcluded(string code)
    {
        for (int i = 0; i < DefaultExclusions.Length; i++)
        {
            if (string.Equals(DefaultExclusions[i], code, StringComparison.Ordinal)) return true;
        }
        return extraExclusions != null && extraExclusions.Contains(code);
    }

    /// <summary>
    /// 把一个枚举的全部可见值折算成 nameCode，按数值升序。
    ///
    /// <para>
    /// 按**数值**去重而不是按名字：同一个数值挂两个名字（枚举别名）时，
    /// 面板上会出现两个指向同一条件的按钮。
    /// </para>
    /// </summary>
    private static List<string> EnumCodes<TEnum>(string kind) where TEnum : struct, Enum
    {
        Type t = typeof(TEnum);
        var values = new SortedSet<int>();
        foreach (string name in Enum.GetNames(t))
        {
            FieldInfo f = t.GetField(name, BindingFlags.Public | BindingFlags.Static);
            if (f == null) continue;
            var browsable = f.GetCustomAttribute<EditorBrowsableAttribute>();
            if (browsable != null && browsable.State == EditorBrowsableState.Never) continue;
            values.Add(Convert.ToInt32(f.GetValue(null)));
        }

        var codes = new List<string>(values.Count);
        foreach (int v in values) codes.Add($"N:{kind}:{v}");
        return codes;
    }

    // ── Traits / SubTraits / Career ────────────────────────────────────
    // 这三组在面板上是预制体里的固定子物体，数量写死在枚举结构里，不需要筛选。
    // 这里只提供「位序 → nameCode」的换算，给标签条按 code 反查图标用。

    public static string TraitCode(int bit) => $"N:t:{bit}";
    public static string SubTraitCode(int bit, bool enemy) => enemy ? $"N:ste:{bit}" : $"N:st:{bit}";

    /// <summary>
    /// Career 的 nameCode 从 1 开始（<c>c-1</c>~<c>c-5</c>），而面板上的子物体位序从 0 开始。
    /// 这个 +1 是历史编号，别顺手「修正」成 0 基，图标文件名就是那样的。
    /// </summary>
    public static string CareerCode(int bit) => $"N:c:{bit + 1}";
}
