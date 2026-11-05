#if UNITY_EDITOR
using System.IO;

/// <summary>
/// 编辑期判断「一个单位目录算不算数」的唯一实现。
///
/// <para>
/// 索引生成器（<c>UnitFilterIndexBuilder</c>）和运行时的索引新鲜度校验
/// （<c>UnitFilterIndex</c> 的 Editor 分支）都必须用同一套判据。两边各写一份的话，
/// 判据一旦分叉，新鲜度校验就会在索引其实没问题的时候天天误报「索引过期」，
/// 然后所有人都学会无视这条报错——校验也就废了。
/// </para>
///
/// <para>
/// 放在运行时程序集里（用 UNITY_EDITOR 包起来）是因为依赖方向只能是
/// Editor 程序集 → 运行时程序集，反过来引用不了。
/// </para>
/// </summary>
public static class UnitAssetScan
{
    public const string CatUnitsRoot = "Assets/Bundled/Units/Cat Units";
    public const string EnemyUnitsRoot = "Assets/Bundled/Units/Enemy Units";

    /// <summary>稀有度 9 是开发测试玩具单位，不进游戏也不进索引。</summary>
    public static readonly int[] ScannedRarities = { 0, 1, 2, 3, 4, 5, 6 };

    /// <summary>
    /// 猫目录名是否合法。只认三位纯数字：4/004locked、1/rrh、4/1220 这类开发备份 /
    /// 工作目录，全项目的扫描都用 i.ToString("000")，它们本来就进不了任何列表。
    /// </summary>
    public static bool IsCatCode(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length != 3) return false;
        for (int i = 0; i < 3; i++)
            if (name[i] < '0' || name[i] > '9') return false;
        return true;
    }

    /// <summary>
    /// 敌人目录名是否合法。只认 e + 三位数字：b100 / c000~c009 / f059 / noca / e101xxx
    /// 不在敌人图鉴的扫描范围内（EnemyIndexCanvas 用 "e" + i.ToString("000")）。
    /// </summary>
    public static bool IsEnemyCode(string name, out int number)
    {
        number = 0;
        if (string.IsNullOrEmpty(name) || name.Length != 4) return false;
        if (name[0] != 'e') return false;
        if (!IsCatCode(name.Substring(1))) return false;
        return int.TryParse(name.Substring(1), out number);
    }

    /// <summary>
    /// 猫的某一阶数据是否完整。要求 data 和 icon_deploy 同时存在：
    /// 缺 data 展示不出角色，缺 icon_deploy 则图鉴的阶按钮会被隐藏
    /// （见 CatIndexCanvas 里 head_icons[i] == null 的分支）。
    /// 两者缺一这一阶对玩家就是不可用的，不能让过滤命中一个点不开的形态。
    /// </summary>
    public static bool CatTierComplete(string unitDir, int tier)
    {
        string tierDir = $"{unitDir}/{tier}";
        if (!Directory.Exists(tierDir)) return false;
        if (!File.Exists($"{tierDir}/data.asset")) return false;
        return HasAssetNamed(tierDir, "icon_deploy");
    }

    public static bool EnemyComplete(string unitDir)
    {
        if (!Directory.Exists(unitDir)) return false;
        if (!File.Exists($"{unitDir}/data.asset")) return false;
        return HasAssetNamed(unitDir, "enemy_icon");
    }

    /// <summary>
    /// 当前资源树里有多少个合格单位。只做目录和文件存在性判断，不加载任何资源，所以很便宜，
    /// 适合在每次进入 Play 时跑一遍来校验索引新鲜度。
    /// </summary>
    public static int CountCompleteUnits()
    {
        int count = 0;

        foreach (int rarity in ScannedRarities)
        {
            string rarityDir = $"{CatUnitsRoot}/{rarity}";
            if (!Directory.Exists(rarityDir)) continue;
            foreach (string dir in Directory.GetDirectories(rarityDir))
            {
                if (!IsCatCode(Path.GetFileName(dir))) continue;
                if (!CatTierComplete(dir, 0)) continue;
                count++;
            }
        }

        if (Directory.Exists(EnemyUnitsRoot))
        {
            foreach (string dir in Directory.GetDirectories(EnemyUnitsRoot))
            {
                if (!IsEnemyCode(Path.GetFileName(dir), out _)) continue;
                if (!EnemyComplete(dir)) continue;
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// 目录里是否有指定名字的资源（忽略扩展名和大小写）。
    /// 不能写死 ".png"：icon_deploy 在工程里 .png 和 .PNG 都有，
    /// AssetDatabase 的路径大小写敏感，写死一种会漏掉另一种。
    /// </summary>
    public static bool HasAssetNamed(string dir, string fileNameWithoutExtension)
    {
        foreach (string path in Directory.GetFiles(dir, fileNameWithoutExtension + ".*"))
        {
            if (path.EndsWith(".meta", System.StringComparison.OrdinalIgnoreCase)) continue;
            return true;
        }
        return false;
    }
}
#endif
