using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 单位头像的按需加载层。列表绑定回调直接问这里要图，不再在进页 / 切稀有度时一次性预加载。
///
/// <para><b>为什么没有 LRU 驱逐</b>（原计划里有，实测前提不成立）：</para>
/// <list type="number">
/// <item><see cref="BundledAddressables.LoadSync{T}"/> 自己就按地址永久缓存 AsyncOperationHandle，
/// 整个文件没有任何释放路径（handleCache 只有读和写）。在它上面做驱逐，资源根本不会被卸载。</item>
/// <item>Units 这个 Addressables 组是 PackTogether（9244 个条目打进同一个 bundle）。
/// 只要游戏还引用着这个 bundle 里的任何资源——战斗中必然引用——bundle 就不会卸载，
/// 释放单个 Sprite 几乎回收不到内存。</item>
/// </list>
/// <para>
/// 所以这里刻意只做「按需 + 不重复解析地址」，不假装在管理内存。要真正做驱逐，
/// 前置条件是给 BundledAddressables 加引用计数释放、并把 Units 拆成多个 bundle，
/// 那是另一摊工作。
/// </para>
///
/// <para><b>按需加载本身的收益是真实的</b>：</para>
/// <list type="bullet">
/// <item>消掉切稀有度时上千次 LoadSync 的单帧突发（真正的卡顿来源）。</item>
/// <item>原先 CatIndexCanvas.EnsureRarityCacheBuilt 会把整个稀有度的 0 阶图标全部预加载，
/// 哪怕一个都没滚动到；按需之后没看过的就不占内存，峰值反而更低。</item>
/// </list>
/// </summary>
public static class UnitIconCache
{
    /// <summary>
    /// 猫头像的键。用结构体而不是字符串：绑定回调在滚动时会被频繁调用，
    /// 每次 $"Units/Cat Units/{r}/{code}/{t}/icon_deploy" 都会分配一个字符串，
    /// 滚几屏就是一地垃圾。命中缓存的路径上一个字符串都不分配。
    /// </summary>
    private readonly struct CatIconKey : IEquatable<CatIconKey>
    {
        public readonly int Rarity;
        public readonly string Code;
        public readonly int Tier;

        public CatIconKey(int rarity, string code, int tier)
        {
            Rarity = rarity;
            Code = code;
            Tier = tier;
        }

        public bool Equals(CatIconKey other) =>
            Rarity == other.Rarity && Tier == other.Tier && string.Equals(Code, other.Code, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is CatIconKey other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = Rarity * 397;
                hash = (hash * 31) + Tier;
                hash = (hash * 31) + (Code != null ? StringComparer.Ordinal.GetHashCode(Code) : 0);
                return hash;
            }
        }
    }

    private static readonly Dictionary<CatIconKey, Sprite> catIcons = new Dictionary<CatIconKey, Sprite>();
    private static readonly Dictionary<string, Sprite> enemyIcons = new Dictionary<string, Sprite>(StringComparer.Ordinal);

    /// <summary>
    /// 取某个猫角色某一阶的部署头像。资源不存在时返回 null，并把这个结论也缓存下来——
    /// 否则每次绑定都会重走一遍 ResolveAddress 的失败路径。
    /// </summary>
    public static Sprite GetCatDeployIcon(int rarity, string code, int tier)
    {
        if (string.IsNullOrEmpty(code)) return null;

        var key = new CatIconKey(rarity, code, tier);
        if (catIcons.TryGetValue(key, out Sprite cached)) return cached;

        Sprite sprite = BundledAddressables.LoadSync<Sprite>(
            $"Units/Cat Units/{rarity}/{code}/{tier}/icon_deploy");
        catIcons[key] = sprite;
        return sprite;
    }

    public static Sprite GetEnemyIcon(string code)
    {
        if (string.IsNullOrEmpty(code)) return null;
        if (enemyIcons.TryGetValue(code, out Sprite cached)) return cached;

        Sprite sprite = BundledAddressables.LoadSync<Sprite>($"Units/Enemy Units/{code}/enemy_icon");
        enemyIcons[code] = sprite;
        return sprite;
    }

    /// <summary>
    /// 丢弃字典内容。注意这<b>不会</b>释放任何资源（见类注释），
    /// 只是让下一次取图重新走一遍 BundledAddressables——除了排查问题，基本没有用处。
    /// </summary>
    public static void Clear()
    {
        catIcons.Clear();
        enemyIcons.Clear();
    }
}
