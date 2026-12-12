using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 过滤索引的运行时入口。页面只跟这里打交道，不关心数据是来自离线索引还是回退扫描。
///
/// <para>
/// 正常路径：<c>Resources.Load</c> 读 <see cref="UnitFilterIndexAsset"/>，几毫秒完事。
/// 回退路径：索引缺失或过期时，用 <see cref="BundledAddressables"/> 现场扫一遍。
/// 回退很慢（上千次 LoadSync），所以是分帧做的，而且只在开发期可能发生——
/// 正式包的索引由构建前钩子生成，不会过期。
/// </para>
/// </summary>
public static class UnitFilterIndex
{
    private const string ResourcePath = "Data/UnitFilterIndex";

    /// <summary>回退扫描时每帧处理多少个单位。纯开发期路径，取值以「不卡死编辑器」为准。</summary>
    private const int FallbackScanPerFrame = 12;

    private static UnitFilterIndexAsset asset;
    private static List<UnitFilterIndexAsset.CatEntry> cats = new List<UnitFilterIndexAsset.CatEntry>();
    private static List<UnitFilterIndexAsset.EnemyEntry> enemies = new List<UnitFilterIndexAsset.EnemyEntry>();

    /// <summary>(rarity, code) → CatEntry，供按 id 直查。</summary>
    private static readonly Dictionary<string, UnitFilterIndexAsset.CatEntry> catById =
        new Dictionary<string, UnitFilterIndexAsset.CatEntry>(StringComparer.Ordinal);

    /// <summary>
    /// 本能并集后的标签缓存，键是 "{rarity}{code}:{tier}"。
    /// 过滤一次要对每个角色的每一阶取标签，不缓存的话每次都要新建一个 TierTags 并合并字符串数组。
    /// </summary>
    private static readonly Dictionary<string, UnitFilterIndexAsset.TierTags> mergedTagsCache =
        new Dictionary<string, UnitFilterIndexAsset.TierTags>(StringComparer.Ordinal);

    private static bool building;

    public static bool IsReady { get; private set; }

    /// <summary>索引是否来自回退扫描（而不是离线资源）。开发期排查用。</summary>
    public static bool UsedFallbackScan { get; private set; }

    public static IReadOnlyList<UnitFilterIndexAsset.CatEntry> Cats => cats;
    public static IReadOnlyList<UnitFilterIndexAsset.EnemyEntry> Enemies => enemies;

    /// <summary>
    /// 确保索引可用。可以被多个页面并发调用：已就绪立刻返回，正在构建则等到构建完。
    /// </summary>
    public static IEnumerator EnsureBuilt()
    {
        if (IsReady) yield break;

        if (building)
        {
            while (building) yield return null;
            yield break;
        }

        building = true;

        bool loaded = TryLoadAsset();
        if (!loaded)
        {
            yield return FallbackScan();
        }

        building = false;
        IsReady = true;
    }

    /// <summary>
    /// 同步取索引。只走「读 Resources 资源」这条路，<b>不做</b>回退扫描。
    ///
    /// <para>
    /// 给那些跑在没有协程可用的时机的调用方用（比如存档重建）。
    /// 返回 false 表示索引这条路不可用，调用方必须有自己的兜底——回退扫描要跨帧，
    /// 在这里同步跑完会把主线程堵几秒。
    /// </para>
    /// </summary>
    public static bool TryEnsureBuiltSync()
    {
        if (IsReady) return true;
        // 正在跑分帧的回退扫描，数据还不完整，别让调用方读到一半。
        if (building) return false;

        building = true;
        bool loaded = TryLoadAsset();
        building = false;
        if (loaded) IsReady = true;
        return loaded;
    }

    /// <summary>
    /// 本能解锁后调用。本能标签是运行时按存档状态并进去的，解锁瞬间缓存就过期了。
    /// </summary>
    public static void InvalidateTalent(int rarity, string code)
    {
        if (string.IsNullOrEmpty(code)) return;
        for (int tier = 0; tier < 4; tier++)
            mergedTagsCache.Remove(MergedKey(rarity, code, tier));
    }

    public static void InvalidateAll()
    {
        mergedTagsCache.Clear();
    }

    public static bool TryGetCat(int rarity, string code, out UnitFilterIndexAsset.CatEntry entry)
    {
        entry = null;
        if (string.IsNullOrEmpty(code)) return false;
        return catById.TryGetValue($"{rarity}{code}", out entry);
    }

    /// <summary>
    /// 某个角色某一阶的有效标签（基础标签 ∪ 生效中的本能标签）。
    ///
    /// <para>
    /// 本能只在 form index &gt;= <see cref="TalentData.MinFormIndex"/> 的阶上生效，
    /// 而且必须存档里真的解锁了——未拥有的角色不可能解锁本能，所以不会透视。
    /// </para>
    /// </summary>
    public static UnitFilterIndexAsset.TierTags GetTierTags(int rarity, string code, int tier, bool talentUnlocked)
    {
        if (!TryGetCat(rarity, code, out var entry)) return EmptyTags;
        return GetTierTags(entry, tier, talentUnlocked);
    }

    public static UnitFilterIndexAsset.TierTags GetTierTags(
        UnitFilterIndexAsset.CatEntry entry, int tier, bool talentUnlocked)
    {
        if (entry == null || tier < 0 || tier > 3) return EmptyTags;
        if (entry.tierTags == null || tier >= entry.tierTags.Length) return EmptyTags;

        var baseTags = entry.tierTags[tier] ?? EmptyTags;

        bool talentApplies = talentUnlocked
                             && entry.talentExists
                             && tier >= TalentData.MinFormIndex
                             && entry.talentTags != null
                             && !entry.talentTags.IsEmpty;
        if (!talentApplies) return baseTags;

        string key = MergedKey(entry.rarity, entry.code, tier);
        if (mergedTagsCache.TryGetValue(key, out var cached)) return cached;

        var merged = UnitTagExtractor.Union(baseTags, entry.talentTags);
        mergedTagsCache[key] = merged;
        return merged;
    }

    private static readonly UnitFilterIndexAsset.TierTags EmptyTags = new UnitFilterIndexAsset.TierTags();

    private static string MergedKey(int rarity, string code, int tier) => $"{rarity}{code}:{tier}";

    // ── 加载离线索引 ───────────────────────────────────────────────────

    private static bool TryLoadAsset()
    {
        asset = Resources.Load<UnitFilterIndexAsset>(ResourcePath);
        if (asset == null)
        {
            Debug.LogWarning($"[UnitFilterIndex] '{ResourcePath}' not found. " +
                             "Falling back to a runtime scan (slow). " +
                             "Run menu TBCX/Rebuild Unit Filter Index to generate it.");
            return false;
        }

        if (asset.formatVersion != UnitFilterIndexAsset.CurrentFormatVersion)
        {
            Debug.LogWarning($"[UnitFilterIndex] Format version mismatch " +
                             $"(asset {asset.formatVersion}, code {UnitFilterIndexAsset.CurrentFormatVersion}). " +
                             "Falling back to a runtime scan. Run menu TBCX/Rebuild Unit Filter Index.");
            return false;
        }

#if UNITY_EDITOR
        // 新鲜度校验只在编辑器里做，因为只有编辑器能便宜地数出「现在实际有多少单位」。
        // 其它环境不需要校验：正式包和开发包的索引都由 IPreprocessBuildWithReport 在构建前
        // 重新生成，按构造就是新的。
        if (!EditorFreshnessCheckPasses(asset))
        {
            return false;
        }
#endif

        Adopt(asset.cats, asset.enemies, fromFallback: false);
        return true;
    }

#if UNITY_EDITOR
    private static bool EditorFreshnessCheckPasses(UnitFilterIndexAsset loaded)
    {
        int actual;
        try
        {
            actual = UnitAssetScan.CountCompleteUnits();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[UnitFilterIndex] Freshness check skipped: {e.Message}");
            return true;                         // 数不出来就别拦着，按有效处理
        }

        if (actual == loaded.sourceUnitCount) return true;

        Debug.LogError($"[UnitFilterIndex] Index is stale: it was built from {loaded.sourceUnitCount} units " +
                       $"but {actual} complete unit folders exist now (built at {loaded.builtAt}). " +
                       "Falling back to a slow runtime scan. " +
                       "Run menu TBCX/Rebuild Unit Filter Index to fix this.");
        return false;
    }
#endif

    // ── 回退扫描 ───────────────────────────────────────────────────────

    /// <summary>
    /// 现场扫一遍全部单位资源。判据必须和 UnitFilterIndexBuilder 完全一致，
    /// 否则「索引过期」和「索引正常」两种情况下的过滤结果会不一样，这种 bug 极难察觉。
    /// 标签提取共用 <see cref="UnitTagExtractor"/>，这里只负责判定「存在性」。
    /// </summary>
    private static IEnumerator FallbackScan()
    {
        Debug.LogWarning("[UnitFilterIndex] Running fallback scan. This is slow and should only happen " +
                         "during development with a missing or stale index.");

        BundledAddressables.EnsureInitialized();

        var scannedCats = new List<UnitFilterIndexAsset.CatEntry>();
        var scannedEnemies = new List<UnitFilterIndexAsset.EnemyEntry>();
        int sinceYield = 0;

        for (int rarity = 0; rarity <= 6; rarity++)
        {
            for (int number = 0; number < 1000; number++)
            {
                string code = number.ToString("000");
                var entry = ScanCat(rarity, code);
                if (entry != null) scannedCats.Add(entry);

                if (++sinceYield >= FallbackScanPerFrame)
                {
                    sinceYield = 0;
                    yield return null;
                }
            }
        }

        for (int number = 0; number < 1000; number++)
        {
            string code = "e" + number.ToString("000");
            var entry = ScanEnemy(code, number);
            if (entry != null) scannedEnemies.Add(entry);

            if (++sinceYield >= FallbackScanPerFrame)
            {
                sinceYield = 0;
                yield return null;
            }
        }

        Adopt(scannedCats, scannedEnemies, fromFallback: true);
        Debug.LogWarning($"[UnitFilterIndex] Fallback scan finished: " +
                         $"{scannedCats.Count} cats + {scannedEnemies.Count} enemies.");
    }

    private static UnitFilterIndexAsset.CatEntry ScanCat(int rarity, string code)
    {
        string root = $"Units/Cat Units/{rarity}/{code}";
        if (!CatTierComplete(root, 0)) return null;

        var upgrade = BundledAddressables.LoadSync<TotalUpgradeCost>($"{root}/upgrade");

        var entry = new UnitFilterIndexAsset.CatEntry
        {
            rarity = rarity,
            code = code,
            tierExists = new bool[4],
            tierTags = new UnitFilterIndexAsset.TierTags[4]
        };

        for (int tier = 0; tier < 4; tier++)
        {
            bool exists = CatTierComplete(root, tier) && TierUnlockable(upgrade, tier);
            entry.tierExists[tier] = exists;
            entry.tierTags[tier] = exists
                ? UnitTagExtractor.FromCharacter(
                    BundledAddressables.LoadSync<CharacterData>($"{root}/{tier}/data"))
                : new UnitFilterIndexAsset.TierTags();
        }

        var talent = BundledAddressables.LoadSync<TalentData>($"{root}/talent");
        entry.talentExists = talent != null;
        entry.talentTags = talent != null
            ? UnitTagExtractor.FromTalent(talent)
            : new UnitFilterIndexAsset.TierTags();

        return entry;
    }

    private static bool CatTierComplete(string root, int tier)
    {
        if (!BundledAddressables.Exists($"{root}/{tier}/data", typeof(CharacterData))) return false;
        return BundledAddressables.Exists($"{root}/{tier}/icon_deploy", typeof(Sprite));
    }

    private static bool TierUnlockable(TotalUpgradeCost upgrade, int tier)
    {
        if (tier <= 0) return true;
        if (upgrade?.cost == null) return false;
        int costIndex = tier - 1;
        if (costIndex >= upgrade.cost.Length) return false;
        var cost = upgrade.cost[costIndex];
        return cost != null && cost.method != UpgradeMethod.unavailable;
    }

    private static UnitFilterIndexAsset.EnemyEntry ScanEnemy(string code, int number)
    {
        string root = $"Units/Enemy Units/{code}";
        if (!BundledAddressables.Exists($"{root}/data", typeof(CharacterData))) return null;
        if (!BundledAddressables.Exists($"{root}/enemy_icon", typeof(Sprite))) return null;

        var cd = BundledAddressables.LoadSync<CharacterData>($"{root}/data");
        if (cd == null) return null;

        return new UnitFilterIndexAsset.EnemyEntry
        {
            code = code,
            number = number,
            categoryId = 0,
            tags = UnitTagExtractor.FromCharacter(cd)
        };
    }

    // ── 装载 ───────────────────────────────────────────────────────────

    private static void Adopt(
        IList<UnitFilterIndexAsset.CatEntry> newCats,
        IList<UnitFilterIndexAsset.EnemyEntry> newEnemies,
        bool fromFallback)
    {
        cats = new List<UnitFilterIndexAsset.CatEntry>(newCats ?? Array.Empty<UnitFilterIndexAsset.CatEntry>());
        enemies = new List<UnitFilterIndexAsset.EnemyEntry>(newEnemies ?? Array.Empty<UnitFilterIndexAsset.EnemyEntry>());

        // 稀有度升序 → 编号升序。生成器和回退扫描本来就是按这个顺序产出的，
        // 这里再排一次是为了让「列表顺序」这件事只由一处决定，不依赖上游的遍历顺序。
        cats.Sort((a, b) =>
        {
            int r = a.rarity.CompareTo(b.rarity);
            return r != 0 ? r : string.CompareOrdinal(a.code, b.code);
        });
        enemies.Sort((a, b) => a.number.CompareTo(b.number));

        catById.Clear();
        for (int i = 0; i < cats.Count; i++)
        {
            var entry = cats[i];
            if (entry == null || string.IsNullOrEmpty(entry.code)) continue;
            catById[entry.SaveId] = entry;
        }

        mergedTagsCache.Clear();
        UsedFallbackScan = fromFallback;
    }
}
