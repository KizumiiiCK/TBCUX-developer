using System;
using UnityEngine;

/// <summary>
/// 角色过滤器用的离线索引：编辑期扫一遍全部单位资源，把过滤需要的标签提取出来存成一份资源，
/// 运行时直接读，不再逐个 LoadSync 角色数据。
///
/// <para>
/// 放在 Resources 而不是 Addressables：它在列表页一进去就要用，不希望它的可用性依赖
/// <c>BundledAddressables.EnsureInitialized</c> 的时序；而且它本身很小。
/// </para>
///
/// <para>
/// 这份资源是**派生数据**，唯一权威来源是 Bundled/Units 下的单位资源。
/// 它过期不会导致错误结果以外的后果，所以运行时在 Editor / Development Build 下会做
/// 新鲜度校验（见 <see cref="UnitFilterIndex"/>），不匹配就回退到运行时扫描。
/// </para>
/// </summary>
public class UnitFilterIndexAsset : ScriptableObject
{
    /// <summary>
    /// 结构版本。改动 <see cref="TierTags"/> / <see cref="CatEntry"/> / <see cref="EnemyEntry"/>
    /// 的字段含义时必须自增，否则旧资源会被当成有效数据读出错误结果。
    /// </summary>
    public const int CurrentFormatVersion = 1;

    [Tooltip("生成时的结构版本。与 CurrentFormatVersion 不符时运行时回退扫描。")]
    public int formatVersion;

    [Tooltip("生成时扫到的单位总数（猫 + 敌）。Editor/Dev 下用来判断索引是否过期。")]
    public int sourceUnitCount;

    [Tooltip("生成时间，纯人读，便于排查「忘了重建索引」。")]
    public string builtAt;

    public CatEntry[] cats = Array.Empty<CatEntry>();
    public EnemyEntry[] enemies = Array.Empty<EnemyEntry>();

    /// <summary>
    /// 一个「形态」的全部可过滤标签。猫的每一阶各一份，敌人只有一份，本能也单独一份。
    /// </summary>
    [Serializable]
    public class TierTags
    {
        /// <summary>bit0..bit9 = Red Flt Blk Mtl Ang Aln Z Re Aku None（与 IndexViewer.TraitsList 子物体顺序一致）</summary>
        public int traitMask;

        /// <summary>bit0..bit3 = Starred Colossus Behemoth Sage</summary>
        public int subMask;

        /// <summary>bit0..bit4 = Warrior Deffender Magician Supporter Practician</summary>
        public int careerMask;

        /// <summary>
        /// 能力图标的 nameCode 列表，编码与 IndexViewer.ShowEAIcons 完全一致
        /// （如 "N:s" / "N:dre:m" / "N:ac:3" / "N:e:12" / "N:a:14" / "N:ra:2" / "N:re:5"）。
        /// 已去重并排序，便于比对和人读。
        /// </summary>
        public string[] eaCodes = Array.Empty<string>();

        public bool IsEmpty =>
            traitMask == 0 && subMask == 0 && careerMask == 0 && (eaCodes == null || eaCodes.Length == 0);

        public bool HasTrait(int bit) => (traitMask & (1 << bit)) != 0;
        public bool HasSubTrait(int bit) => (subMask & (1 << bit)) != 0;
        public bool HasCareer(int bit) => (careerMask & (1 << bit)) != 0;

        public bool HasEaCode(string nameCode)
        {
            if (eaCodes == null || string.IsNullOrEmpty(nameCode)) return false;
            for (int i = 0; i < eaCodes.Length; i++)
                if (string.Equals(eaCodes[i], nameCode, StringComparison.Ordinal)) return true;
            return false;
        }
    }

    [Serializable]
    public class CatEntry
    {
        [Tooltip("稀有度 0..6。稀有度 9 是开发测试玩具单位，不入索引。")]
        public int rarity;

        [Tooltip("三位编号，如 \"000\"。")]
        public string code;

        /// <summary>
        /// 长度 4。第 t 阶是否存在。
        /// 判据：data 资源存在，且 t &gt; 0 时还要求 upgrade.cost[t-1].method != unavailable。
        /// </summary>
        public bool[] tierExists = new bool[4];

        /// <summary>长度 4，与 <see cref="tierExists"/> 对齐；不存在的阶为空标签（非 null）。</summary>
        public TierTags[] tierTags = new TierTags[4];

        /// <summary>该角色做了 talent 资源（不代表玩家解锁了）。</summary>
        public bool talentExists;
        /// <summary>
        /// 本能自身的标签。**刻意不在编辑期并进 tierTags**：
        /// 本能是否解锁是存档状态，编辑期算不出来，只能运行时按
        /// （talent_unlocked &amp;&amp; tier &gt;= TalentData.MinFormIndex）做并集。
        /// </summary>
        public TierTags talentTags = new TierTags();

        [NonSerialized] private string cachedSaveId;

        /// <summary>
        /// 存档里用的四位 id，稀有度 + 三位编号。
        /// 缓存住是因为列表绑定和过滤都会高频取它，每次拼字符串就是一地垃圾。
        /// </summary>
        public string SaveId => cachedSaveId ??= $"{rarity}{code}";
    }

    [Serializable]
    public class EnemyEntry
    {
        [Tooltip("敌人编号，如 \"e002\"。")]
        public string code;

        [Tooltip("数字编号，EnemyMeetSave 的下标。")]
        public int number;

        [Tooltip("预留：未来可能的 e / b / p 分类，当前恒为 0。")]
        public int categoryId;

        public TierTags tags = new TierTags();
    }
}
