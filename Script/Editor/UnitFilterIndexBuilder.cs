using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// 编辑期扫描 Bundled/Units 下的单位资源，生成 <see cref="UnitFilterIndexAsset"/>。
///
/// <para>
/// 入口有两个：菜单 <c>TBCX/Rebuild Unit Filter Index</c>，以及构建前自动重建
/// （<see cref="IPreprocessBuildWithReport"/>）。后者保证正式包里的索引永远不会是过期的——
/// 索引是派生数据，忘了重建就会得到和资源对不上的过滤结果，而这种错误在打包后很难发现。
/// </para>
///
/// <para>
/// 「哪些目录算数、哪一阶算完整」这些判据全部来自 <see cref="UnitAssetScan"/>，
/// 和运行时的索引新鲜度校验共用同一套实现，防止两边分叉。
/// </para>
/// </summary>
public class UnitFilterIndexBuilder : IPreprocessBuildWithReport
{
    private const string OutputDir = "Assets/Resources/Data";
    private const string OutputPath = OutputDir + "/UnitFilterIndex.asset";

    public int callbackOrder => 0;

    public void OnPreprocessBuild(BuildReport report)
    {
        Debug.Log("[UnitFilterIndex] Rebuilding index before build...");
        Build(interactive: false);
    }

    [MenuItem("TBCX/Rebuild Unit Filter Index")]
    public static void RebuildFromMenu()
    {
        Build(interactive: true);
    }

    public static UnitFilterIndexAsset Build(bool interactive)
    {
        var warnings = new List<string>();

        List<UnitFilterIndexAsset.CatEntry> cats = ScanCats(warnings);
        List<UnitFilterIndexAsset.EnemyEntry> enemies = ScanEnemies(warnings);

        if (!Directory.Exists(OutputDir)) Directory.CreateDirectory(OutputDir);

        var asset = AssetDatabase.LoadAssetAtPath<UnitFilterIndexAsset>(OutputPath);
        bool isNew = asset == null;
        if (isNew) asset = ScriptableObject.CreateInstance<UnitFilterIndexAsset>();

        asset.formatVersion = UnitFilterIndexAsset.CurrentFormatVersion;
        asset.cats = cats.ToArray();
        asset.enemies = enemies.ToArray();
        // 必须和 UnitAssetScan.CountCompleteUnits 用同一套判据数出来，否则运行时的新鲜度校验
        // 会在索引其实没问题的时候误报，然后所有人都学会无视这条报错，校验也就废了。
        asset.sourceUnitCount = cats.Count + enemies.Count;
        asset.builtAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

        if (isNew) AssetDatabase.CreateAsset(asset, OutputPath);
        else EditorUtility.SetDirty(asset);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        string summary = $"[UnitFilterIndex] Built {cats.Count} cats + {enemies.Count} enemies -> {OutputPath}";
        Debug.Log(summary);

        if (warnings.Count > 0)
        {
            // 汇总成一条而不是逐条刷屏：资源缺失通常成批出现（一个在做的单位缺好几阶）。
            Debug.LogWarning($"[UnitFilterIndex] {warnings.Count} issue(s) while scanning:\n  "
                             + string.Join("\n  ", warnings));
        }

        if (interactive)
        {
            EditorUtility.DisplayDialog("Unit Filter Index",
                $"{summary}\n\n{warnings.Count} warning(s). 详情见 Console。", "OK");
        }

        return asset;
    }

    // ── 猫 ─────────────────────────────────────────────────────────────

    private static List<UnitFilterIndexAsset.CatEntry> ScanCats(List<string> warnings)
    {
        var result = new List<UnitFilterIndexAsset.CatEntry>();

        foreach (int rarity in UnitAssetScan.ScannedRarities)
        {
            string rarityDir = $"{UnitAssetScan.CatUnitsRoot}/{rarity}";
            if (!Directory.Exists(rarityDir)) continue;

            foreach (string codeDir in Directory.GetDirectories(rarityDir).OrderBy(p => p, StringComparer.Ordinal))
            {
                string code = Path.GetFileName(codeDir);
                if (!UnitAssetScan.IsCatCode(code)) continue;

                UnitFilterIndexAsset.CatEntry entry = BuildCatEntry(rarity, code, warnings);
                if (entry != null) result.Add(entry);
            }
        }

        return result;
    }

    private static UnitFilterIndexAsset.CatEntry BuildCatEntry(int rarity, string code, List<string> warnings)
    {
        string unitDir = $"{UnitAssetScan.CatUnitsRoot}/{rarity}/{code}";

        // 0 阶必须数据完整，否则这个角色根本不该出现在任何列表里。
        // 只有图标没有 data 的是开发中刻意留着的半成品，不进游戏。
        if (!UnitAssetScan.CatTierComplete(unitDir, 0)) return null;

        var upgrade = AssetDatabase.LoadAssetAtPath<TotalUpgradeCost>($"{unitDir}/upgrade.asset");
        if (upgrade == null)
        {
            warnings.Add($"{rarity}/{code}: missing upgrade.asset, tiers 1-3 treated as unavailable.");
        }

        var entry = new UnitFilterIndexAsset.CatEntry
        {
            rarity = rarity,
            code = code,
            tierExists = new bool[4],
            tierTags = new UnitFilterIndexAsset.TierTags[4]
        };

        for (int tier = 0; tier < 4; tier++)
        {
            bool exists = UnitAssetScan.CatTierComplete(unitDir, tier) && TierUnlockable(upgrade, tier);
            entry.tierExists[tier] = exists;

            if (!exists)
            {
                entry.tierTags[tier] = new UnitFilterIndexAsset.TierTags();
                continue;
            }

            var cd = AssetDatabase.LoadAssetAtPath<CharacterData>($"{unitDir}/{tier}/data.asset");
            if (cd == null)
            {
                warnings.Add($"{rarity}/{code}/{tier}: data.asset exists but failed to load as CharacterData.");
                entry.tierExists[tier] = false;
                entry.tierTags[tier] = new UnitFilterIndexAsset.TierTags();
                continue;
            }

            entry.tierTags[tier] = UnitTagExtractor.FromCharacter(cd);
        }

        var talent = AssetDatabase.LoadAssetAtPath<TalentData>($"{unitDir}/talent.asset");
        entry.talentExists = talent != null;
        entry.talentTags = talent != null
            ? UnitTagExtractor.FromTalent(talent)
            : new UnitFilterIndexAsset.TierTags();

        // 做了 talent 资源却没在 upgrade 上开放，等于这条路玩家永远走不到。
        // 不影响索引正确性（运行时还要查存档的 talent_unlocked），但通常是漏配。
        if (entry.talentExists && upgrade != null && !upgrade.talent_available)
        {
            warnings.Add($"{rarity}/{code}: talent.asset exists but upgrade.talent_available is false.");
        }

        return entry;
    }

    /// <summary>0 阶恒可用；1-3 阶要求 upgrade 里对应的进化方式不是 unavailable。</summary>
    private static bool TierUnlockable(TotalUpgradeCost upgrade, int tier)
    {
        if (tier <= 0) return true;
        if (upgrade?.cost == null) return false;
        int costIndex = tier - 1;
        if (costIndex >= upgrade.cost.Length) return false;
        var cost = upgrade.cost[costIndex];
        return cost != null && cost.method != UpgradeMethod.unavailable;
    }

    // ── 敌 ─────────────────────────────────────────────────────────────

    private static List<UnitFilterIndexAsset.EnemyEntry> ScanEnemies(List<string> warnings)
    {
        var result = new List<UnitFilterIndexAsset.EnemyEntry>();
        if (!Directory.Exists(UnitAssetScan.EnemyUnitsRoot)) return result;

        foreach (string codeDir in Directory.GetDirectories(UnitAssetScan.EnemyUnitsRoot)
                                            .OrderBy(p => p, StringComparer.Ordinal))
        {
            string code = Path.GetFileName(codeDir);
            if (!UnitAssetScan.IsEnemyCode(code, out int number)) continue;
            if (!UnitAssetScan.EnemyComplete(codeDir)) continue;

            var cd = AssetDatabase.LoadAssetAtPath<CharacterData>($"{codeDir}/data.asset");
            if (cd == null)
            {
                warnings.Add($"{code}: data.asset exists but failed to load as CharacterData.");
                continue;
            }

            result.Add(new UnitFilterIndexAsset.EnemyEntry
            {
                code = code,
                number = number,
                categoryId = 0,
                tags = UnitTagExtractor.FromCharacter(cd)
            });
        }

        return result;
    }
}
