using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 光环的作用阵营。相对于光环主人，不是绝对的猫/敌——同一份 data.asset 会跑在两侧
/// （变身 ChangePhase、保护单位召唤等），写死绝对阵营的话换边就失效。
/// Default(0) 表示「用被动子类自己的默认值」，这样老 data.asset 里 scope=0 不会误读成某个阵营。
/// </summary>
public enum AuraScope
{
    Default = 0,
    Allies = 1,
    Opponents = 2,
    Both = 3,
}

/// <summary>
/// 光环类被动的父类：周期性地把某种效果「续租」给自己周围 ±Radius 范围内的单位。
///
/// <para>核心约定——只续租，不撤销。</para>
/// 父类不维护「谁在范围内」的集合，也不做 enter/exit 配对，只是每隔 TickInterval 帧
/// 对当前范围内的目标把租约续到 LeaseFrames 帧。离开范围 = 不再续期 = 自然过期。
/// 这样主人阵亡、主人变身（ChangePhase 会直接销毁旧对象）、目标被 KB 出范围、目标进隐身、
/// 目标死亡、关卡结束这些路径全都不需要单独兜。
///
/// <para>因此 <see cref="RenewLease"/> 必须幂等</para>
/// ——「每 tick 调一次」和「同一 tick 调三次」结果必须一样。否则多光环重叠 / tick 抖动
/// 会把效果叠成指数（例如伤害 x1.5 叠十次变成 57 倍）。
///
/// <para>光环不受诅咒影响</para>
/// 这是有意为之：诅咒只封「对属性」和「对职业」两类能力（见 Character.IsCursed 的注释），
/// 而 CharacterAbility 本身就声明了 "These effects are not going to be cursed"。
/// </summary>
public abstract class AuraPassive : PassiveSkill
{
    // 扫描用的共享缓冲。光环 tick 是串行的（AuraTicker.Tick 里一个个跑），不会重入。
    private static readonly List<Character> scanBuffer = new List<Character>(64);

    private int configuredRadius;
    private AuraScope configuredScope = AuraScope.Default;

    /// <summary>由 AbilityInstaller 在装载时注入 CharacterAbility 的 radius / scope 两个扩展字段。</summary>
    public void SetAuraValues(int radius, int scope)
    {
        configuredRadius = radius;
        configuredScope = (scope >= (int)AuraScope.Allies && scope <= (int)AuraScope.Both)
            ? (AuraScope)scope
            : AuraScope.Default;
    }

    /// <summary>每多少帧扫一次。别设成 1：全场光环每帧扫全队没必要，6 帧（0.1 秒）足够跟手。</summary>
    protected virtual int TickInterval => 6;

    /// <summary>策划没填 radius 时的默认半径（同样是 /100 之前的原始值）。</summary>
    protected virtual int DefaultRadius => 0;

    /// <summary>世界单位半径。和攻击范围同量纲，所以同样是 /100。</summary>
    protected float Radius => (configuredRadius > 0 ? configuredRadius : DefaultRadius) / 100f;

    protected virtual AuraScope DefaultScope => AuraScope.Allies;

    protected AuraScope Scope => configuredScope != AuraScope.Default ? configuredScope : DefaultScope;

    /// <summary>是否也作用于主人自己。默认 false：要自己吃就在主人身上单独配一个对应能力。</summary>
    protected virtual bool IncludeSelf => false;

    /// <summary>
    /// 是否作用于隐身单位。默认：增益（Allies）照常覆盖自家隐身单位；
    /// 减益（Opponents）跟随主人的 CanTargetUndetectable，和攻击判定保持一致。
    /// </summary>
    protected virtual bool AffectsUndetectable(Character owner, bool targetingAllies)
    {
        if (targetingAllies) return true;
        return owner != null && owner.CanTargetUndetectable();
    }

    /// <summary>
    /// 单次租约时长。至少给两个 tick 的余量，否则目标会在「过期」和「续租」之间抖动，
    /// 表现成效果一闪一闪。
    /// </summary>
    protected virtual int LeaseFrames => Mathf.Max(duration, TickInterval * 2);

    /// <summary>额外筛选（属性 / 职业 / 血量阈值等）。默认全收。</summary>
    protected virtual bool AffectsTarget(Character owner, Character target) => true;

    /// <summary>
    /// 给单个目标续一次租约。<b>必须幂等</b>：A 类效果走 EffectInstaller.Inflict
    /// （KeepLongerDuration 天然幂等），B 类授予能力要按 AbilityName 去重 + max 合并。
    /// </summary>
    protected abstract void RenewLease(Character owner, Character target, int leaseFrames);

    // 出场和中途装载（变身、宝物等）两条路都要注册；AuraTicker.Register 自己去重。
    public override void OnDeployUnit(Character character) => AuraTicker.Register(character, this);
    public override void OnAddingAbility(Character character) => AuraTicker.Register(character, this);
    public override void OnFinalDead(Character character) => AuraTicker.Unregister(character, this);

    internal int GetTickInterval() => Mathf.Max(1, TickInterval);

    /// <summary>AuraTicker 调。owner 已保证非 null。</summary>
    internal void Tick(Character owner)
    {
        float radius = Radius;
        if (radius <= 0f) return;
        // KB 中光环失效，和「KB 状态不参与目标判定」保持一致。
        if (owner.IsOnKB()) return;

        CharacterTargetManager mgr = CharacterTargetManager.Instance;
        if (mgr == null) return;

        AuraScope scope = Scope;
        bool ownerIsCat = owner.IsCat();
        int lease = LeaseFrames;
        if (lease <= 0) return;

        scanBuffer.Clear();
        if (scope != AuraScope.Opponents)
        {
            mgr.AppendCharactersInRange(owner, radius, ownerIsCat, scanBuffer,
                IncludeSelf ? null : owner, AffectsUndetectable(owner, true));
        }
        if (scope != AuraScope.Allies)
        {
            mgr.AppendCharactersInRange(owner, radius, !ownerIsCat, scanBuffer,
                null, AffectsUndetectable(owner, false));
        }

        for (int i = 0; i < scanBuffer.Count; i++)
        {
            Character target = scanBuffer[i];
            if (target == null) continue;
            if (!AffectsTarget(owner, target)) continue;
            RenewLease(owner, target, lease);
        }
        scanBuffer.Clear();
    }
}

/// <summary>
/// 全场光环的中央驱动。故意不做成 MonoBehaviour：由 CharacterTargetManager 的整表 tick
/// 末尾调用 <see cref="Tick"/>，那时 null 已清理、列表已按 x 排序，范围查询的二分才有效。
///
/// <para>不给每个光环起协程</para>
/// N 个单位各起一个协程每帧唤醒是最差解；这里按索引错峰，把全场光环的扫描开销摊平到各帧。
/// </summary>
public static class AuraTicker
{
    private struct Entry
    {
        public Character owner;
        public AuraPassive aura;
    }

    private static readonly List<Entry> entries = new List<Entry>(32);
    private static int frame;

    public static void Register(Character owner, AuraPassive aura)
    {
        if (owner == null || aura == null) return;
        for (int i = 0; i < entries.Count; i++)
        {
            // OnDeployUnit 和 OnAddingAbility 都会注册，这里去重。
            if (entries[i].aura == aura && entries[i].owner == owner) return;
        }
        entries.Add(new Entry { owner = owner, aura = aura });
    }

    public static void Unregister(Character owner, AuraPassive aura)
    {
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            if (entries[i].aura == aura && entries[i].owner == owner) entries.RemoveAt(i);
        }
    }

    /// <summary>
    /// 主人被销毁（阵亡 / 变身 / 关卡结束清场）后 owner 会变成 null，在这里顺手出队，
    /// 所以除了 OnFinalDead 之外不需要任何显式注销路径，静态状态也不会跨关泄漏。
    /// </summary>
    public static void Tick()
    {
        frame++;
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            Entry e = entries[i];
            if (e.owner == null || e.aura == null)
            {
                entries.RemoveAt(i);
                continue;
            }
            // 按索引错峰，避免同一帧全场光环一起扫。
            if ((frame + i) % e.aura.GetTickInterval() != 0) continue;
            e.aura.Tick(e.owner);
        }
    }
}

/// <summary>
/// IllusoryAura（虚化环境）：在主人 ±radius 范围内，让友方单位动态获得「按主人的针对属性闪避」
/// 的能力，概率 = probability，闪避成功后的无敌窗 = duration 帧。
/// 不含主人自己（要自己吃就在主人身上单独配一个闪避类能力）。
/// </summary>
public class IllusoryAura : AuraPassive
{
    /// <summary>radius 没填时退回 intensity，兼容「用 intensity 当半径」的旧配法。</summary>
    protected override int DefaultRadius => intensity;

    protected override AuraScope DefaultScope => AuraScope.Allies;

    protected override bool IncludeSelf => false;

    /// <summary>闪避窗口是 duration，不能让它参与租约时长的 max，否则窗口长会把租约拖长。</summary>
    protected override int LeaseFrames => TickInterval * 2;

    protected override void RenewLease(Character owner, Character target, int leaseFrames)
    {
        // 授予的是「主人的针对属性」，所以传 owner.traits；Dodge 组件内部按属性并集合并。
        Dodge.Grant(target, owner.traits, probability, duration, leaseFrames);
    }
}

/// <summary>
/// 「授予能力」类光环的基类：把一个 <see cref="AbilityName"/> 续租给范围内的单位。
///
/// <para>为什么这类光环必须填 radius</para>
/// intensity 已经被「授予强度」占用（例如 150 = 伤害 x1.5），所以不像 IllusoryAura 那样
/// 能拿 intensity 当半径的退路。radius 留 0 的话 Radius 算出来是 0，Tick 直接早退。
///
/// <para>授予现有被动只需三行</para>
/// 继承它并 override GrantedAbility 指向 skillMap 里已注册的任意能力（暴击、波动、破盾……），
/// probability / duration / intensity 会原样透传给被授予的被动。
/// </summary>
public abstract class AuraGrantPassive : AuraPassive
{
    protected abstract AbilityName GrantedAbility { get; }

    protected virtual int GrantedProbability => probability;
    protected virtual int GrantedDuration => duration;
    protected virtual int GrantedIntensity => intensity;

    protected override void RenewLease(Character owner, Character target, int leaseFrames)
    {
        GrantedAbilities.Renew(target, GrantedAbility, GrantedProbability, GrantedDuration, GrantedIntensity, leaseFrames);
    }
}

/// <summary>范围内友方打出的伤害 x intensity%。intensity=150 就是 1.5 倍。</summary>
public class DamageUpAura : AuraGrantPassive
{
    protected override AbilityName GrantedAbility => AbilityName.damageUp;
}

/// <summary>范围内友方受到的伤害 x intensity%。intensity=50 就是减半。</summary>
public class DamageReduceAura : AuraGrantPassive
{
    protected override AbilityName GrantedAbility => AbilityName.damageReduce;
}

/// <summary>
/// 伤害提升：本单位打出的伤害 x intensity%。
///
/// <para>为什么是钩子乘法而不是改字段</para>
/// 这个项目里没有「运行时可逆的数值修正」这条链路：SetMAXmuiltipier 是只增不减的累加
/// （MAX_muiltipier += ratio-1），ChangeSpeed 是绝对赋值且 Slow/Stop 已经在互相避让，
/// PassiveBuff 那一组全是出场前改 CharacterData。在钩子上就地乘一下则完全无状态——
/// 不需要撤销、天然幂等、和 Weaken / ATK_Buffer 抢同一个标量的老问题也沾不上。
///
/// <para>Order = OrderMultiplier</para>
/// 排在所有原有被动之后，于是 Aux_SelfDamage 之类「把 dmg 置 0」的被动先生效，
/// 0 x 1.5 还是 0；而关卡限制的阈值判定（Aux_MaxDMGBlock / MinDMGBlock）留在 Order 0，
/// 按原始伤害判，理由见 PassiveSkill.Order 的注释。
/// </summary>
public class DamageUp : PassiveSkill
{
    public override int Order => OrderMultiplier;

    public override void OnAttacking(Character character, ref float dmg, ref List<AttackType> types)
    {
        // intensity<=0 当没配，绝不能让它变成「伤害 x0」。治疗（负数）也不参与放大。
        if (intensity <= 0 || dmg <= 0f) return;
        dmg *= intensity / 100f;
    }
}

/// <summary>
/// 减伤：本单位受到的伤害 x intensity%。intensity=50 即减半。
/// 不覆写 CanModifyHealing，所以对治疗（负数 DMG）的改写会被分发器丢弃；
/// 这里还额外早退一次，免得将来有人改了那个开关就把奶量也砍半。
/// </summary>
public class DamageReduce : PassiveSkill
{
    public override int Order => OrderMultiplier;

    public override void OnBeforeTakeDamage(Character character, ref float DMG, List<AttackType> atkTypes)
    {
        if (intensity <= 0 || DMG <= 0f) return;
        DMG *= intensity / 100f;
    }
}
