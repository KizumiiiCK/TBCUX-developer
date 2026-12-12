using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 「被光环授予的能力」的租约容器。一个角色最多挂一份，按 <see cref="AbilityName"/> 建字典，
/// 所以无论多少个光环同时照着它，同一种能力身上永远只有一个被动实例。
///
/// <para>为什么不是一种授予一个 E 组件</para>
/// GetComponent&lt;T&gt; 只能拿到第一个同类组件，同时授予「伤害提升 + 减伤」就查不准了。
/// 单容器 + 字典天然去重，而去重是租约模型的硬要求：光环每 tick 都会续租一次，
/// 若不去重，伤害 x1.5 跑十个 tick 就会叠成 57 倍。
///
/// <para>强度怎么合并</para>
/// 同种能力取各字段的最大值，不相乘——两个减伤光环重叠不会把伤害砍到 0.25 倍。
/// 为了让「强的光环走了、弱的还在」能回落，强度是按「续租周期」提交的：
/// 周期内累积 max，周期末提交给被动实例。所以强度变化最多滞后一个租约窗口（约 0.2 秒），
/// 而不是一直卡在历史最高值。
///
/// <para>能授予什么、不能授予什么</para>
/// 只适合「纯钩子型」被动：效果在 OnAttacking / OnBeforeTakeDamage 这类钩子里就地结算，
/// 不往角色身上写状态。这种被动摘掉就等于撤销，所以租约过期是干净的。
/// 反之，<b>会在 OnAddingAbility / OnDeployUnit 里改写角色状态的被动不能这样授予</b>，
/// 例如 Ghost（SetAttackStartMinTargets）、ATK_Buffer（SetMAXmuiltipier 只增不减）、
/// 各类 Self*Debuff（挂 E 组件）——RemovePassiveEffect 不会把那些写出去的状态收回来。
///
/// <para>自带 + 光环授予会叠乘</para>
/// 租约字典只认自己授予的那一份。如果单位在 data.asset 里本来就配了同一个能力，
/// 那就是两个独立实例，乘法类会相乘（自带 1.5 × 光环 1.5 = 2.25）。
/// 这是有意保留的设计组合，不是 bug；不想叠就别在同一单位上重复配。
/// </summary>
public class GrantedAbilities : MonoBehaviour
{
    private sealed class Lease
    {
        public PassiveSkill passive;
        public int remaining;       // 租约剩余帧
        public int cycleRemaining;  // 本次强度提交周期剩余帧
        public int cycleFrames;
        // 本周期内各光环报上来的最大值，周期末提交。
        public int accProbability;
        public int accDuration;
        public int accIntensity;
    }

    private readonly Dictionary<AbilityName, Lease> leases = new Dictionary<AbilityName, Lease>();
    private readonly List<AbilityName> expiredBuffer = new List<AbilityName>(4);
    private Character owner;

    private void Awake()
    {
        owner = GetComponent<Character>();
    }

    /// <summary>
    /// 给 target 续一次「授予能力」的租约。幂等：同一 tick 调多次和调一次等价。
    /// probability / duration / intensity 原样透传给被授予的被动，所以也能用来授予
    /// skillMap 里已注册的任何现有被动（暴击、波动、破盾……），不必为此新写类。
    /// </summary>
    public static void Renew(Character target, AbilityName ability, int probability, int duration, int intensity, int leaseFrames)
    {
        if (target == null || leaseFrames <= 0) return;
        if (ability == AbilityName.none) return;

        GrantedAbilities container = target.GetComponent<GrantedAbilities>();
        if (container == null) container = target.gameObject.AddComponent<GrantedAbilities>();
        container.RenewInternal(ability, probability, duration, intensity, leaseFrames);
    }

    private void RenewInternal(AbilityName ability, int probability, int duration, int intensity, int leaseFrames)
    {
        // AddComponent 当帧 Awake 还没跑，这里补一次，免得第一次续租拿不到 owner。
        if (owner == null) owner = GetComponent<Character>();
        if (owner == null) return;

        if (!leases.TryGetValue(ability, out Lease lease))
        {
            PassiveSkill passive = AbilityInstaller.Create(ability, probability, duration, intensity);
            if (passive == null) return; // 没在 skillMap 里注册的能力，静默忽略

            lease = new Lease
            {
                passive = passive,
                cycleFrames = leaseFrames,
            };
            leases.Add(ability, lease);
            AbilityInstaller.Install(owner, passive);
        }

        if (probability > lease.accProbability) lease.accProbability = probability;
        if (duration > lease.accDuration) lease.accDuration = duration;
        if (intensity > lease.accIntensity) lease.accIntensity = intensity;
        if (leaseFrames > lease.remaining) lease.remaining = leaseFrames;
        if (leaseFrames > lease.cycleFrames) lease.cycleFrames = leaseFrames;
    }

    private void FixedUpdate()
    {
        if (leases.Count == 0) return;

        foreach (KeyValuePair<AbilityName, Lease> pair in leases)
        {
            Lease lease = pair.Value;
            lease.remaining--;
            lease.cycleRemaining--;
            if (lease.cycleRemaining <= 0)
            {
                // 整个周期一次续租都没来 = 光环已经不照着了，租约马上就要过期，
                // 这时千万不能把 0 提交下去：intensity=0 对乘法类被动意味着「伤害 x0」。
                if (lease.accIntensity > 0 || lease.accProbability > 0 || lease.accDuration > 0)
                {
                    lease.passive.SetPassiveValues(pair.Key, lease.accProbability, lease.accDuration, lease.accIntensity);
                }
                lease.accProbability = 0;
                lease.accDuration = 0;
                lease.accIntensity = 0;
                lease.cycleRemaining = Mathf.Max(1, lease.cycleFrames);
            }
            if (lease.remaining <= 0) expiredBuffer.Add(pair.Key);
        }

        for (int i = 0; i < expiredBuffer.Count; i++)
        {
            AbilityName ability = expiredBuffer[i];
            if (!leases.TryGetValue(ability, out Lease lease)) continue;
            if (owner != null) owner.RemovePassiveEffect(lease.passive);
            leases.Remove(ability);
        }
        expiredBuffer.Clear();
    }
}
