using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 从 <see cref="CharacterData"/> / <see cref="TalentData"/> 里提取过滤用标签。
///
/// <para>
/// 编辑期的索引生成器和运行时的回退扫描都走这里，保证两条路径产出的标签完全一致——
/// 否则「索引过期回退扫描」时过滤结果会和正常情况不一样，这种 bug 极难察觉。
/// </para>
///
/// <para>
/// 产出的 nameCode 编码必须与 <c>IndexViewer.ShowEAIcons</c> / <c>IndexViewer.CollectTalentHighlights</c>
/// 完全一致，否则过滤面板上点的图标和角色身上挂的图标对不上号。改动前先看那两个方法。
/// </para>
/// </summary>
public static class UnitTagExtractor
{
    // ── Trait / SubTrait / Career 的位序 ────────────────────────────────
    // 与 IndexViewer.ApplyTraitGroups 里传给 ApplyTraits 的数组顺序严格一致，
    // 也就是过滤面板上 TraitsList / SubTraitsList / CareerList 的子物体顺序。
    public const int TraitBitCount = 10;   // Red Flt Blk Mtl Ang Aln Z Re Aku None
    public const int SubTraitBitCount = 4; // Starred Colossus Behemoth Sage
    public const int CareerBitCount = 5;   // Warrior Deffender Magician Supporter Practician

    public static UnitFilterIndexAsset.TierTags FromCharacter(CharacterData cd)
    {
        var tags = new UnitFilterIndexAsset.TierTags();
        if (cd == null) return tags;

        tags.traitMask = TraitMask(cd.traits);
        tags.subMask = SubTraitMask(cd.subtraits);
        tags.careerMask = CareerMask(cd.career);

        var codes = new List<string>();
        if (cd.isEliteUnit) codes.Add("N:s");
        AppendDre(codes, cd.DRE);
        AppendAgainstCareer(codes, cd.againstCareer);
        AppendEffects(codes, "e", cd.characterEffects);
        AppendAbilities(codes, cd.abilities);
        AppendAtkTypeResistances(codes, cd.atkTypeResis);
        AppendEffects(codes, "re", cd.effectResistances);
        tags.eaCodes = Finalize(codes);

        return tags;
    }

    /// <summary>
    /// 本能自身的标签。注意本能资源没有 isEliteUnit 字段，所以永远不会带 "N:s"——
    /// 这与 IndexViewer.CollectTalentHighlights 的行为一致。
    /// </summary>
    public static UnitFilterIndexAsset.TierTags FromTalent(TalentData talent)
    {
        var tags = new UnitFilterIndexAsset.TierTags();
        if (talent == null) return tags;

        tags.traitMask = TraitMask(talent.traits);
        tags.subMask = SubTraitMask(talent.subtraits);
        tags.careerMask = CareerMask(talent.career);

        var codes = new List<string>();
        AppendDre(codes, talent.DRE);
        AppendAgainstCareer(codes, talent.againstCareer);
        AppendEffects(codes, "e", talent.characterEffects);
        AppendAbilities(codes, talent.abilities);
        AppendAtkTypeResistances(codes, talent.atkTypeResis);
        AppendEffects(codes, "re", talent.effectResistances);
        tags.eaCodes = Finalize(codes);

        return tags;
    }

    /// <summary>
    /// 基础标签与本能标签的并集。本能只在 form index &gt;= TalentData.MinFormIndex 的阶上生效，
    /// 而且必须存档里真的解锁了——这两个条件由调用方判断，这里只负责合并。
    /// </summary>
    public static UnitFilterIndexAsset.TierTags Union(
        UnitFilterIndexAsset.TierTags baseTags, UnitFilterIndexAsset.TierTags extra)
    {
        if (extra == null || extra.IsEmpty) return baseTags;
        if (baseTags == null || baseTags.IsEmpty) return extra;

        var merged = new UnitFilterIndexAsset.TierTags
        {
            traitMask = baseTags.traitMask | extra.traitMask,
            subMask = baseTags.subMask | extra.subMask,
            careerMask = baseTags.careerMask | extra.careerMask
        };

        var codes = new List<string>();
        if (baseTags.eaCodes != null) codes.AddRange(baseTags.eaCodes);
        if (extra.eaCodes != null) codes.AddRange(extra.eaCodes);
        merged.eaCodes = Finalize(codes);

        return merged;
    }

    // ── 位掩码 ─────────────────────────────────────────────────────────

    public static int TraitMask(Traits t)
    {
        if (t == null) return 0;
        int m = 0;
        if (t.Red) m |= 1 << 0;
        if (t.Flt) m |= 1 << 1;
        if (t.Blk) m |= 1 << 2;
        if (t.Mtl) m |= 1 << 3;
        if (t.Ang) m |= 1 << 4;
        if (t.Aln) m |= 1 << 5;
        if (t.Z) m |= 1 << 6;
        if (t.Re) m |= 1 << 7;
        if (t.Aku) m |= 1 << 8;
        if (t.None) m |= 1 << 9;
        return m;
    }

    public static int SubTraitMask(SubTraits s)
    {
        if (s == null) return 0;
        int m = 0;
        if (s.Starred) m |= 1 << 0;
        if (s.Colossus) m |= 1 << 1;
        if (s.Behemoth) m |= 1 << 2;
        if (s.Sage) m |= 1 << 3;
        return m;
    }

    public static int CareerMask(Careers c)
    {
        if (c == null) return 0;
        int m = 0;
        if (c.Warrior) m |= 1 << 0;
        if (c.Deffender) m |= 1 << 1;
        if (c.Magician) m |= 1 << 2;
        if (c.Supporter) m |= 1 << 3;
        if (c.Practician) m |= 1 << 4;
        return m;
    }

    // ── nameCode 片段 ──────────────────────────────────────────────────

    private static void AppendDre(List<string> codes, DamageRelatedEffect dre)
    {
        if (dre == null) return;
        if (dre.massiveDamage) codes.Add("N:dre:m");
        if (dre.insaneDamage) codes.Add("N:dre:i");
        if (dre.tough) codes.Add("N:dre:t");
        if (dre.aegis) codes.Add("N:dre:a");
        if (dre.strongAgainst) codes.Add("N:dre:s");
    }

    private static void AppendAgainstCareer(List<string> codes, AgainstCareer ac)
    {
        if (ac == null) return;
        if (ac.AggainstWarrior) codes.Add("N:ac:1");
        if (ac.AggainstDeffender) codes.Add("N:ac:2");
        if (ac.AggainstMagician) codes.Add("N:ac:3");
        if (ac.AggainstSupporter) codes.Add("N:ac:4");
        if (ac.AggainstPractician) codes.Add("N:ac:5");
    }

    private static void AppendEffects(List<string> codes, string kind, CharacterEffect[] effects)
    {
        if (effects == null) return;
        for (int i = 0; i < effects.Length; i++)
        {
            if (effects[i] == null) continue;
            codes.Add($"N:{kind}:{Convert.ToInt32(effects[i].name)}");
        }
    }

    private static void AppendAbilities(List<string> codes, CharacterAbility[] abilities)
    {
        if (abilities == null) return;
        for (int i = 0; i < abilities.Length; i++)
        {
            if (abilities[i] == null) continue;
            codes.Add($"N:a:{Convert.ToInt32(abilities[i].name)}");
        }
    }

    private static void AppendAtkTypeResistances(List<string> codes, AttackTypeResistance[] resis)
    {
        if (resis == null) return;
        for (int i = 0; i < resis.Length; i++)
        {
            if (resis[i] == null) continue;
            codes.Add($"N:ra:{Convert.ToInt32(resis[i].type)}");
        }
    }

    /// <summary>
    /// 去重 + 排序。排序是为了让索引资源的 diff 稳定（同样的数据不会因为枚举顺序变化而产生噪音 diff），
    /// 顺带也让人工核对容易些。过滤判定本身不依赖顺序。
    /// </summary>
    private static string[] Finalize(List<string> codes)
    {
        if (codes == null || codes.Count == 0) return Array.Empty<string>();
        var set = new HashSet<string>(codes, StringComparer.Ordinal);
        var result = new string[set.Count];
        set.CopyTo(result);
        Array.Sort(result, StringComparer.Ordinal);
        return result;
    }
}
