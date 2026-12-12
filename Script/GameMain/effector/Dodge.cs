using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 「被外部授予的闪避」。和 <see cref="DodgePassive"/>（角色自带闪避）是两套东西：
/// 自带闪避读的是受击者自己的针对属性（Character.incomingTraitCorresponding），
/// 而本组件读的是授予方（光环主人）的针对属性——所以判定必须放在 ReceiveAttack 里做，
/// 那里 enemyTraits 还在形参上；放到 OnBeforeTakeDamage 就拿不到攻击者属性了。
///
/// 生命周期走租约模型：光环每 tick 调一次 <see cref="Grant"/> 续期，离开范围不再续期、
/// duration 归零后 E.FixedUpdate 自己 Destroy。因此没有任何「撤销」路径需要兜
/// （主人阵亡 / 变身 / 目标被 KB 出范围 / 目标进隐身 / 关卡结束全部自动失效）。
/// </summary>
public class Dodge : E
{
    // 多个光环重叠时：属性取并集、概率取最高、无敌窗取最长。
    // 全是幂等的 max 合并，所以「每 tick 续一次」和「续十次」结果一样。
    private readonly Traits grantedTraits = new Traits();
    private int dodgeChance;
    private int windowFrames;
    private float invulnerableUntil = -1f;

    /// <summary>增益效果，不占 debuff 图标槽。</summary>
    protected override bool UsesSlot => false;

    public override void EffectInitializer()
    {
        effectName = EffectName.dodge;
        if (etarget != null) etarget.SetDodgeEffect(this);
    }

    public override void RemoveEffect()
    {
        if (etarget != null) etarget.ClearDodgeEffect(this);
    }

    /// <summary>这是增益，不能计进「承受 debuff 时长」的熟练度统计。</summary>
    protected override void ReportEffectDuration() { }

    /// <summary>
    /// 给 target 续一次闪避租约。auraTraits 是授予方的针对属性，probability 是每次受击的
    /// 闪避概率，invulnFrames 是闪避成功后的无敌窗长度，leaseFrames 是本次租约时长。
    /// </summary>
    public static void Grant(Character target, Traits auraTraits, int probability, int invulnFrames, int leaseFrames)
    {
        if (target == null || auraTraits == null) return;
        if (probability <= 0 || leaseFrames <= 0) return;

        Dodge dodge = target.GetComponent<Dodge>();
        // Destroy 是延迟销毁：同一帧内还能 GetComponent 到一个「将死」的组件，给它续命是无效的。
        // 正常情况（tick 间隔 < 租约时长）碰不到，这里只是保险。
        if (dodge != null && dodge.duration <= 0) dodge = null;
        if (dodge == null) dodge = target.gameObject.AddComponent<Dodge>();

        dodge.Absorb(auraTraits, probability, invulnFrames, leaseFrames);
    }

    private void Absorb(Traits auraTraits, int probability, int invulnFrames, int leaseFrames)
    {
        grantedTraits.Red |= auraTraits.Red;
        grantedTraits.Flt |= auraTraits.Flt;
        grantedTraits.Blk |= auraTraits.Blk;
        grantedTraits.Mtl |= auraTraits.Mtl;
        grantedTraits.Ang |= auraTraits.Ang;
        grantedTraits.Aln |= auraTraits.Aln;
        grantedTraits.Z |= auraTraits.Z;
        grantedTraits.Re |= auraTraits.Re;
        grantedTraits.Aku |= auraTraits.Aku;
        grantedTraits.None |= auraTraits.None;

        if (probability > dodgeChance) dodgeChance = probability;
        if (invulnFrames > windowFrames) windowFrames = invulnFrames;
        if (leaseFrames > duration) duration = leaseFrames;

        // 复用已有组件时 Start/EffectInitializer 不会再跑一遍，所以这里补一次注册。
        // 组件刚 AddComponent 还没跑 Start 时 etarget 为 null，交给 EffectInitializer 注册。
        if (etarget != null) etarget.SetDodgeEffect(this);
    }

    /// <summary>
    /// 受击时判定。true 表示本次攻击被闪避。调用点在 ReceiveAttack 里，必须保证 DMG &gt; 0
    /// （治疗是负数，绝不能被闪避）。
    /// </summary>
    public bool TryDodge(Traits attackerTraits, List<AttackType> atkTypes)
    {
        // 无敌窗内无条件免疫。DodgePassive 的窗口只免针对属性命中的伤害。
        if (invulnerableUntil >= 0f && Time.fixedTime <= invulnerableUntil) return true;
        if (dodgeChance <= 0) return false;
        // 友方攻击（治疗/辅助）不参与闪避：攻击者属性和「针对属性」在这条路上没有意义。
        if (atkTypes != null && atkTypes.Contains(AttackType.friendly)) return false;
        if (!Corresponds(attackerTraits)) return false;
        if (Random.Range(0, 100) >= dodgeChance) return false;

        if (windowFrames > 0) invulnerableUntil = Time.fixedTime + windowFrames * Time.fixedDeltaTime;
        return true;
    }

    private bool Corresponds(Traits attackerTraits)
    {
        if (attackerTraits == null) return false;
        return (attackerTraits.Red && grantedTraits.Red) ||
               (attackerTraits.Flt && grantedTraits.Flt) ||
               (attackerTraits.Blk && grantedTraits.Blk) ||
               (attackerTraits.Mtl && grantedTraits.Mtl) ||
               (attackerTraits.Ang && grantedTraits.Ang) ||
               (attackerTraits.Aln && grantedTraits.Aln) ||
               (attackerTraits.Z && grantedTraits.Z) ||
               (attackerTraits.Re && grantedTraits.Re) ||
               (attackerTraits.Aku && grantedTraits.Aku) ||
               (attackerTraits.None && grantedTraits.None);
    }
}
