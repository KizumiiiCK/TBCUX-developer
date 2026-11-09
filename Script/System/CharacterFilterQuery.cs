using System.Collections.Generic;

/// <summary>
/// 按过滤条件挑出列表要显示的角色。
///
/// <para>
/// 三个页面（猫图鉴 / 编队 / 敌人图鉴）都要做同一件事：遍历索引、查存档、跑判定。
/// 写三遍的话迟早会出现「图鉴里筛出来的猫在编队里找不到」这种对不上号的 bug。
/// </para>
/// </summary>
public static class CharacterFilterQuery
{
    /// <summary>
    /// 挑出命中的猫，按稀有度升序、编号升序。
    ///
    /// <para>
    /// 索引本身就是按这个顺序生成的（稀有度外层循环、编号 Ordinal 排序），
    /// 所以顺序遍历即可，不用再排一次。
    /// </para>
    /// </summary>
    /// <param name="requireOwned">
    /// 额外的硬条件，与 <see cref="CharacterFilterCriteria.UnlockedOnly"/> 取或。
    /// 编队页用它强制「只看已获得」而不污染共享条件——猫图鉴和编队页共用同一份条件，
    /// 把 UnlockedOnly 写回去会让玩家回到图鉴时发现「隐藏未拥有」莫名被打开了。
    /// </param>
    public static void CollectCats(
        CharacterFilterCriteria criteria, List<UnitFilterIndexAsset.CatEntry> into, bool requireOwned = false)
    {
        if (into == null) return;
        into.Clear();
        if (criteria == null) return;

        var effective = criteria.EffectiveForCat();
        var all = UnitFilterIndex.Cats;
        for (int i = 0; i < all.Count; i++)
        {
            var entry = all[i];
            if (entry == null) continue;
            if (MatchesCat(effective, entry, requireOwned)) into.Add(entry);
        }
    }

    /// <summary>只数不收集。面板上的实时命中数用它，省掉每次点击都建一个 List。</summary>
    public static int CountCats(CharacterFilterCriteria criteria, bool requireOwned = false)
    {
        if (criteria == null) return 0;
        var effective = criteria.EffectiveForCat();
        var all = UnitFilterIndex.Cats;
        int n = 0;
        for (int i = 0; i < all.Count; i++)
        {
            var entry = all[i];
            if (entry == null) continue;
            if (MatchesCat(effective, entry, requireOwned)) n++;
        }
        return n;
    }

    /// <summary>
    /// 单只猫的判定。查存档拿解锁状态，再交给 <see cref="CharacterFilterEvaluator"/>。
    ///
    /// <para>
    /// 存档查询走 <see cref="CharacterUpgradeSave.GetDetails"/>，它有内存缓存
    /// （Phase 0 做的），所以这里对 245 只猫连续调用不会每次都碰磁盘。
    /// </para>
    /// </summary>
    private static bool MatchesCat(
        CharacterFilterCriteria effective, UnitFilterIndexAsset.CatEntry entry, bool requireOwned)
    {
        var ud = CharacterUpgradeSave.GetDetails(entry.SaveId);
        bool[] tiers = ud?.tire_unlocked;
        bool owned = tiers != null && tiers.Length > 0 && tiers[0];

        if (requireOwned && !owned) return false;

        return CharacterFilterEvaluator.MatchesCat(
            effective, entry, owned, ud != null && ud.talent_unlocked, tiers);
    }

    /// <summary>
    /// 挑出命中的敌人。
    /// </summary>
    /// <param name="showAll">
    /// 调试开关 <c>indexShowAll</c>。为 true 时所有敌人都算「已遭遇」，
    /// 这样 UnlockedOnly 就等于不生效——不然开了调试开关还被遭遇状态挡着，很怪。
    /// </param>
    public static void CollectEnemies(
        CharacterFilterCriteria criteria, List<UnitFilterIndexAsset.EnemyEntry> into, bool showAll)
    {
        if (into == null) return;
        into.Clear();
        if (criteria == null) return;

        var all = UnitFilterIndex.Enemies;
        for (int i = 0; i < all.Count; i++)
        {
            var entry = all[i];
            if (entry == null) continue;
            if (MatchesEnemy(criteria, entry, showAll)) into.Add(entry);
        }
    }

    public static int CountEnemies(CharacterFilterCriteria criteria, bool showAll)
    {
        if (criteria == null) return 0;
        var all = UnitFilterIndex.Enemies;
        int n = 0;
        for (int i = 0; i < all.Count; i++)
        {
            var entry = all[i];
            if (entry == null) continue;
            if (MatchesEnemy(criteria, entry, showAll)) n++;
        }
        return n;
    }

    private static bool MatchesEnemy(
        CharacterFilterCriteria criteria, UnitFilterIndexAsset.EnemyEntry entry, bool showAll)
    {
        bool met = showAll || EnemyMeetSave.GetUnlocked(entry.number);
        return CharacterFilterEvaluator.MatchesEnemy(criteria, entry, met);
    }
}
