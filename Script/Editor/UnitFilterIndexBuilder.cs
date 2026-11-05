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
/// </summary>
public class UnitFilterIndexBuilder : IPreprocessBuildWithReport
{
    private const string CatUnitsRoot = "Assets/Bundled/Units/Cat Units";
    private const string EnemyUnitsRoot = "Assets/Bundled/Units/Enemy Units";
    private const string OutputDir = "Assets/Resources/Data";
    private const string OutputPath = OutputDir + "/UnitFilterIndex.asset";

    /// <summary>稀有度 9 是开发测试玩具单位，不进游戏也不进索引（决策 Y / AK）。</summary>
    private static readonly int[] ScannedRarities = { 0, 1, 2, 3, 4, 5, 6 };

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
            // 用一条汇总而不是逐条刷屏：资源缺失通常是成批出现的（一个在做的单位缺好几阶）。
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

        foreach (int rarity in ScannedRarities)
        {
            string rarityDir = $"{CatUnitsRoot}/{rarity}";
            if (!Directory.Exists(rarityDir)) continue;

            foreach (string codeDir in Directory.GetDirectories(rarityDir).OrderBy(p => p, StringComparer.Ordinal))
            {
                string code = Path.GetFileName(codeDir);

                // 只认三位纯数字目录。像 4/004locked、1/rrh、4/1220 这类目录是开发中的备份 /
                // 工作目录，全项目的扫描都用 i.ToString("000")，它们本来就进不了任何列表，
                // 索引也必须跟着忽略，否则会凭空多出游戏里不存在的角色。
                if (!IsThreeDigitCode(code)) continue;

                UnitFilterIndexAsset.CatEntry entry = BuildCatEntry(rarity, code, warnings);
                if (entry != null) result.Add(entry);
            }
        }

        return result;
    }

    private static UnitFilterIndexAsset.CatEntry BuildCatEntry(int rarity, string code, List<string> warnings)
    {
        string unitDir = $"{CatUnitsRoot}/{rarity}/{code}";

        // 0 阶必须数据完整，否则这个角色根本不该出现在任何列表里（决策：严格判定）。
        // 只有图标没有 data 的是开发中刻意留着的半成品，不进游戏。
        if (!TierDataComplete(unitDir, 0)) return null;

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
            bool exists = TierDataComplete(unitDir, tier) && TierUnlockable(upgrade, tier);
            entry.tierExists[tier] = exists;

            if (!exists)
            {
                entry.tierTags[tier] = new UnitFilterIndexAsset.TierTags();
                continue;
            }

            var cd = AssetDatabase.LoadAssetAtPath<CharacterData>($"{unitDir}/{tier}/data.asset");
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

    /// <summary>
    /// 某一阶的数据是否完整。要求 data 和 icon_deploy 同时存在：
    /// 缺 data 则展示不出角色，缺 icon_deploy 则图鉴的阶按钮会被隐藏（见 CatIndexCanvas
    /// 的 head_icons[i] == null 分支）。两者缺一，这一阶对玩家就是不可用的，
    /// 不能让过滤命中一个点不开的形态。
    /// </summary>
    private static bool TierDataComplete(string unitDir, int tier)
    {
        string tierDir = $"{unitDir}/{tier}";
        if (!Directory.Exists(tierDir)) return false;
        if (AssetDatabase.LoadAssetAtPath<CharacterData>($"{tierDir}/data.asset") == null) return false;
        return HasAssetNamed(tierDir, "icon_deploy");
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
        if (!Directory.Exists(EnemyUnitsRoot)) return result;

        foreach (string codeDir in Directory.GetDirectories(EnemyUnitsRoot).OrderBy(p => p, StringComparer.Ordinal))
        {
            string code = Path.GetFileName(codeDir);

            // 只认 e + 三位数字。b100 / c000 / f059 / noca / e101xxx 这些目录不在敌人图鉴的
            // 扫描范围内（EnemyIndexCanvas 用的是 "e" + i.ToString("000")），索引保持一致。
            if (!IsEnemyCode(code, out int number)) continue;

            // 和猫一样严格：data 和 enemy_icon 都要有。
            var cd = AssetDatabase.LoadAssetAtPath<CharacterData>($"{codeDir}/data.asset");
            if (cd == null) continue;
            if (!HasAssetNamed(codeDir, "enemy_icon")) continue;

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

    // ── 工具 ───────────────────────────────────────────────────────────

    private static bool IsThreeDigitCode(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length != 3) return false;
        for (int i = 0; i < 3; i++)
            if (name[i] < '0' || name[i] > '9') return false;
        return true;
    }

    private static bool IsEnemyCode(string name, out int number)
    {
        number = 0;
        if (string.IsNullOrEmpty(name) || name.Length != 4) return false;
        if (name[0] != 'e') return false;
        if (!IsThreeDigitCode(name.Substring(1))) return false;
        number = int.Parse(name.Substring(1));
        return true;
    }

    /// <summary>
    /// 目录里是否有指定名字的资源（忽略扩展名和大小写）。
    /// 不能写死 ".png"：icon_deploy 在工程里 .png 和 .PNG 都有，
    /// AssetDatabase 的路径是大小写敏感的，写死一种会漏掉另一种。
    /// </summary>
    private static bool HasAssetNamed(string dir, string fileNameWithoutExtension)
    {
        foreach (string path in Directory.GetFiles(dir, fileNameWithoutExtension + ".*"))
        {
            if (path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
            return true;
        }
        return false;
    }
}
