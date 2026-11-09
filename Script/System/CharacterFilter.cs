using System;
using System.Collections.Generic;
using System.Text;

/// <summary>
/// AND / OR 的语义。
///
/// <para>
/// <b>And</b> = 「同时具备」：一个角色必须有<b>某一个形态</b>同时满足所有被选中的条件。
/// <b>Or</b> = 「具备任一」：某个形态命中任意一条就算。
/// </para>
///
/// <para>
/// 刻意不做第三种「组内 OR、组间 AND」的模式。那种模式解释起来要三句话，
/// 而玩家真正想表达的无非「又红又黑」和「红的或黑的」两件事。
/// </para>
/// </summary>
public enum CharacterFilterMode
{
    And = 0,
    Or = 1,
}

/// <summary>
/// 一份过滤条件。可变对象，面板编辑的是它的副本，点确定才写回。
///
/// <para>
/// 五个组的语义不完全一样：
/// </para>
/// <list type="bullet">
/// <item><b>稀有度</b>：组内恒为 OR（一个角色不可能有两个稀有度），与其它组之间恒为 AND，
/// 不受 <see cref="Mode"/> 影响。</item>
/// <item><b>Traits / SubTraits / Career / EA</b>：这四组的所有选中项合起来按 <see cref="Mode"/> 判定，
/// 组的边界只是 UI 上的视觉分区，不参与判定。</item>
/// </list>
///
/// <para>
/// 空集 = 该组不参与过滤，不是「什么都不匹配」。
/// </para>
/// </summary>
public class CharacterFilterCriteria
{
    /// <summary>
    /// 全空时猫列表默认展示的稀有度。跟改动前「进页显示 Normal」的表现一致。
    /// </summary>
    public const int FallbackRarity = 0;

    public CharacterFilterMode Mode = CharacterFilterMode.And;

    /// <summary>稀有度 0..6。空 = 不按稀有度过滤。</summary>
    public readonly HashSet<int> Rarities = new HashSet<int>();

    /// <summary>Trait 位序 0..9，见 <see cref="UnitTagExtractor.TraitBitCount"/>。</summary>
    public readonly HashSet<int> Traits = new HashSet<int>();

    /// <summary>SubTrait 位序 0..3。猫和敌人用同一组位序，只是图标不同。</summary>
    public readonly HashSet<int> SubTraits = new HashSet<int>();

    /// <summary>Career 位序 0..4。</summary>
    public readonly HashSet<int> Careers = new HashSet<int>();

    /// <summary>能力图标的 nameCode，编码与 IndexViewer 一致（如 "N:s" / "N:a:14"）。</summary>
    public readonly HashSet<string> EACodes = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// 只看已获得的角色。
    ///
    /// <para>
    /// 独立于 AND/OR 的硬条件：它描述的是「我想看哪些角色」，
    /// 而不是「角色得有什么能力」，混进 OR 里会让「未拥有的角色」凭一个 trait 就冒出来。
    /// </para>
    /// </summary>
    public bool UnlockedOnly = false;

    /// <summary>除稀有度之外有没有条件。为 false 时能力判定整体短路为命中。</summary>
    public bool HasAbilityCondition =>
        Traits.Count > 0 || SubTraits.Count > 0 || Careers.Count > 0 || EACodes.Count > 0;

    /// <summary>
    /// 全组皆空（含稀有度）。
    ///
    /// <para>
    /// 这是个<b>合法且默认</b>的状态，不是错误：表示「玩家没选过条件」，
    /// 猫列表此时回退到 <see cref="FallbackRarity"/>（见 <see cref="EffectiveForCat"/>）。
    /// </para>
    ///
    /// <para>
    /// 注意它和「显式只选了稀有度 0」结果相同但语义不同：前者在面板上
    /// 一个稀有度都不高亮，后者高亮 Normal。所以回退逻辑必须放在判定时做，
    /// 不能塞进 <see cref="Default"/>——否则一开面板 Normal 就是亮的。
    /// </para>
    /// </summary>
    public bool IsEmpty => Rarities.Count == 0 && !HasAbilityCondition;

    /// <summary>被选中的条件总数，面板上显示用。</summary>
    public int SelectedCount =>
        Rarities.Count + Traits.Count + SubTraits.Count + Careers.Count + EACodes.Count;

    /// <summary>
    /// 初始条件：什么都不选。猫列表会因此回退到 <see cref="FallbackRarity"/>，
    /// 表现上和改动前的「进页显示 9 只基础猫」一样，但面板上不会高亮任何按钮。
    /// </summary>
    public static CharacterFilterCriteria Default()
    {
        return new CharacterFilterCriteria();
    }

    /// <summary>敌人页没有稀有度组，也没有回退稀有度：全空 = 显示全部敌人。</summary>
    public static CharacterFilterCriteria DefaultForEnemy()
    {
        return new CharacterFilterCriteria();
    }

    /// <summary>
    /// 猫列表实际生效的条件。
    ///
    /// <para>
    /// 全空时返回一份「只选稀有度 0」的克隆，其余情况返回自身。
    /// 这让「没选条件」和改动前的进页表现一致，而不是把 245 只猫全灌进列表。
    /// </para>
    ///
    /// <para>
    /// <see cref="UnlockedOnly"/> 和 <see cref="Mode"/> 要带过去：它们不是「条件」而是
    /// 「怎么看这些条件」，回退时不该跟丢。玩家只勾了「只看已获得」而没选其它条件时，
    /// 应该看到「稀有度 0 里已拥有的那几只」，这正是改动前「隐藏未拥有」开关的表现。
    /// </para>
    /// </summary>
    public CharacterFilterCriteria EffectiveForCat()
    {
        if (!IsEmpty) return this;
        var c = new CharacterFilterCriteria
        {
            Mode = Mode,
            UnlockedOnly = UnlockedOnly,
        };
        c.Rarities.Add(FallbackRarity);
        return c;
    }

    public CharacterFilterCriteria Clone()
    {
        var c = new CharacterFilterCriteria
        {
            Mode = Mode,
            UnlockedOnly = UnlockedOnly,
        };
        c.Rarities.UnionWith(Rarities);
        c.Traits.UnionWith(Traits);
        c.SubTraits.UnionWith(SubTraits);
        c.Careers.UnionWith(Careers);
        c.EACodes.UnionWith(EACodes);
        return c;
    }

    /// <summary>把 other 的内容整体搬过来。刻意不换对象，调用方可能持有引用。</summary>
    public void CopyFrom(CharacterFilterCriteria other)
    {
        if (other == null) return;
        Mode = other.Mode;
        UnlockedOnly = other.UnlockedOnly;
        Rarities.Clear(); Rarities.UnionWith(other.Rarities);
        Traits.Clear(); Traits.UnionWith(other.Traits);
        SubTraits.Clear(); SubTraits.UnionWith(other.SubTraits);
        Careers.Clear(); Careers.UnionWith(other.Careers);
        EACodes.Clear(); EACodes.UnionWith(other.EACodes);
    }

    public void Clear()
    {
        Mode = CharacterFilterMode.And;
        UnlockedOnly = false;
        Rarities.Clear();
        Traits.Clear();
        SubTraits.Clear();
        Careers.Clear();
        EACodes.Clear();
    }

    /// <summary>
    /// 内容是否完全一致。面板点确定时用它判断「什么都没改」，
    /// 没改就直接关闭，不重建列表、不丢滚动位置。
    ///
    /// <para>
    /// <see cref="Mode"/> 只在确实有多于一个能力条件时才比较：
    /// 单条件下 AND 和 OR 的结果必然相同，为此重建列表是白费。
    /// </para>
    /// </summary>
    public bool ContentEquals(CharacterFilterCriteria other)
    {
        if (other == null) return false;
        if (UnlockedOnly != other.UnlockedOnly) return false;
        if (!Rarities.SetEquals(other.Rarities)) return false;
        if (!Traits.SetEquals(other.Traits)) return false;
        if (!SubTraits.SetEquals(other.SubTraits)) return false;
        if (!Careers.SetEquals(other.Careers)) return false;
        if (!EACodes.SetEquals(other.EACodes)) return false;

        int abilityCount = Traits.Count + SubTraits.Count + Careers.Count + EACodes.Count;
        if (abilityCount > 1 && Mode != other.Mode) return false;
        return true;
    }

    /// <summary>
    /// 内容哈希。给列表指纹比对用——条件变了列表就得重建。
    ///
    /// <para>
    /// 集合用<b>异或累加</b>而不是按顺序乘加：HashSet 的遍历顺序不保证稳定，
    /// 按顺序算会让同一份条件在不同时刻算出不同的值，指纹就没意义了。
    /// </para>
    /// </summary>
    public int ContentHash()
    {
        int h = 17;
        h = h * 31 + (UnlockedOnly ? 1 : 0);
        int abilityCount = Traits.Count + SubTraits.Count + Careers.Count + EACodes.Count;
        // 和 ContentEquals 保持一致：单条件时 AND/OR 结果相同，不计入指纹。
        if (abilityCount > 1) h = h * 31 + (int)Mode;

        int acc = 0;
        // unchecked：哈希滊出是预期行为，不是错误。
        unchecked
        {
            foreach (int v in Rarities) acc ^= v * (int)0x9E3779B1 + 1;
            h = h * 31 + acc; acc = 0;
            foreach (int v in Traits) acc ^= v * (int)0x85EBCA77 + 2;
            h = h * 31 + acc; acc = 0;
            foreach (int v in SubTraits) acc ^= v * (int)0xC2B2AE3D + 3;
            h = h * 31 + acc; acc = 0;
            foreach (int v in Careers) acc ^= v * 0x27D4EB2F + 4;
            h = h * 31 + acc; acc = 0;
            foreach (string v in EACodes) acc ^= v.GetHashCode();
            h = h * 31 + acc;
        }
        return h;
    }

    public override string ToString()
    {
        var sb = new StringBuilder();
        sb.Append(Mode == CharacterFilterMode.And ? "AND" : "OR");
        if (UnlockedOnly) sb.Append(" owned");
        if (Rarities.Count > 0) sb.Append(" R").Append(Rarities.Count);
        if (Traits.Count > 0) sb.Append(" T").Append(Traits.Count);
        if (SubTraits.Count > 0) sb.Append(" S").Append(SubTraits.Count);
        if (Careers.Count > 0) sb.Append(" C").Append(Careers.Count);
        if (EACodes.Count > 0) sb.Append(" E").Append(EACodes.Count);
        return sb.ToString();
    }
}

/// <summary>
/// 过滤判定。
///
/// <para>
/// 核心是**逐阶严格判定**：AND 模式下「0 阶克红、2 阶克黑」的猫，
/// 用 AND + (克红, 克黑) 过滤时<b>不</b>命中。这是刻意的——
/// 否则玩家会以为这只猫有某个形态能同时克两色，带着错误预期去编队。
/// </para>
/// </summary>
public static class CharacterFilterEvaluator
{
    /// <summary>
    /// 猫是否命中。
    /// </summary>
    /// <param name="talentUnlocked">
    /// 存档里本能是否已解锁。由调用方查存档后传入，而不是在这里查：
    /// 列表构建会对几百个角色连续调用本方法，存档查询虽有内存缓存但仍有字典开销，
    /// 更重要的是让这个函数保持纯粹、可单测。
    /// </param>
    /// <param name="ownedTiers">
    /// 存档里每一阶是否解锁，长度至少 4；传 null 表示不按解锁状态限制阶。
    /// 未拥有的角色传 null，这样它的全部存在阶都参与判定——
    /// 没有 tire_unlocked 可依据，只能按「资源上存在的形态」算。
    /// </param>
    public static bool MatchesCat(
        CharacterFilterCriteria c,
        UnitFilterIndexAsset.CatEntry entry,
        bool owned,
        bool talentUnlocked,
        bool[] ownedTiers)
    {
        if (c == null || entry == null) return false;

        // ── 硬条件：只看已获得 ──
        if (c.UnlockedOnly && !owned) return false;

        // ── 稀有度：组内 OR，与其它组 AND，不受 Mode 影响 ──
        if (c.Rarities.Count > 0 && !c.Rarities.Contains(entry.rarity)) return false;

        // ── 能力条件为空则不再过滤 ──
        if (!c.HasAbilityCondition) return true;

        for (int tier = 0; tier < 4; tier++)
        {
            if (!TierIsCandidate(entry, tier, owned, ownedTiers)) continue;

            var tags = UnitFilterIndex.GetTierTags(entry, tier, talentUnlocked);
            if (TierMatches(c, tags, forEnemy: false)) return true;
        }
        return false;
    }

    public static bool MatchesEnemy(CharacterFilterCriteria c, UnitFilterIndexAsset.EnemyEntry entry, bool met)
    {
        if (c == null || entry == null) return false;
        if (c.UnlockedOnly && !met) return false;
        // 敌人没有稀有度组，Rarities 在敌人页恒为空；万一被写进来也不该拿它过滤敌人。
        if (!c.HasAbilityCondition) return true;
        return TierMatches(c, entry.tags ?? EmptyTags, forEnemy: true);
    }

    /// <summary>
    /// 这一阶要不要参与判定。
    ///
    /// <para>
    /// 已拥有的角色只看「已解锁的阶」：玩家关心的是现在能用什么，
    /// 而不是「这只猫四阶以后会克红」。未拥有的角色没有解锁状态可依据，
    /// 就看资源上存在的全部阶。
    /// </para>
    /// </summary>
    private static bool TierIsCandidate(
        UnitFilterIndexAsset.CatEntry entry, int tier, bool owned, bool[] ownedTiers)
    {
        if (entry.tierExists == null || tier >= entry.tierExists.Length) return false;
        if (!entry.tierExists[tier]) return false;
        if (!owned || ownedTiers == null) return true;
        return tier < ownedTiers.Length && ownedTiers[tier];
    }

    /// <summary>
    /// 单个形态是否满足全部（AND）或任一（OR）条件。
    ///
    /// <para>
    /// 四组条件在这里是**平摊**的，组的边界不参与判定——
    /// AND 模式下「克红 + 战士」要求同一个形态既克红又是战士，
    /// 和「克红 + 克黑」要求同时克两色是同一套规则，没有特例。
    /// </para>
    /// </summary>
    private static bool TierMatches(
        CharacterFilterCriteria c, UnitFilterIndexAsset.TierTags tags, bool forEnemy)
    {
        if (tags == null) tags = EmptyTags;
        bool and = c.Mode == CharacterFilterMode.And;

        foreach (int bit in c.Traits)
        {
            bool hit = tags.HasTrait(bit);
            if (and) { if (!hit) return false; }
            else if (hit) return true;
        }
        foreach (int bit in c.SubTraits)
        {
            bool hit = tags.HasSubTrait(bit);
            if (and) { if (!hit) return false; }
            else if (hit) return true;
        }
        foreach (int bit in c.Careers)
        {
            bool hit = tags.HasCareer(bit);
            if (and) { if (!hit) return false; }
            else if (hit) return true;
        }
        foreach (string code in c.EACodes)
        {
            bool hit = tags.HasEaCode(code);
            if (and) { if (!hit) return false; }
            else if (hit) return true;
        }

        // AND 走到这里说明一条都没落空；OR 走到这里说明一条都没命中。
        return and;
    }

    private static readonly UnitFilterIndexAsset.TierTags EmptyTags = new UnitFilterIndexAsset.TierTags();
}

/// <summary>
/// 跨页共享的过滤条件。
///
/// <para>
/// 猫和敌人各一份：两者的标签体系（SubTrait 图标）和可用组（敌人没有稀有度）都不同，
/// 共用一份会让「在敌人页选的条件」跑到猫图鉴上。
/// </para>
///
/// <para>
/// 猫图鉴和编队页<b>共用</b>同一份：这两页经常来回跳，玩家在图鉴里筛出「克红的猫」
/// 然后去编队页编队，期望看到的还是那批猫。
/// </para>
///
/// <para>
/// 静态状态必须有明确的清空点，否则就是存档级的隐式状态。
/// 清空点是回到 BaseCanvas（见 <see cref="ResetAll"/> 的调用方）——
/// 也就是玩家离开「角色相关的页面群」的时刻。
/// </para>
/// </summary>
public static class CharacterFilterSession
{
    private static CharacterFilterCriteria cat;
    private static CharacterFilterCriteria enemy;

    /// <summary>猫图鉴与编队页共用。</summary>
    public static CharacterFilterCriteria Cat => cat ??= CharacterFilterCriteria.Default();

    /// <summary>敌人图鉴专用。</summary>
    public static CharacterFilterCriteria Enemy => enemy ??= CharacterFilterCriteria.DefaultForEnemy();

    /// <summary>回到 BaseCanvas 时调用，把过滤条件恢复成初始状态。</summary>
    public static void ResetAll()
    {
        cat = CharacterFilterCriteria.Default();
        enemy = CharacterFilterCriteria.DefaultForEnemy();
    }
}
