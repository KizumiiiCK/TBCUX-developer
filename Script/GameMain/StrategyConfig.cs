using UnityEngine;

/// <summary>
/// 单位实际生效档位与玩家所选档位不一致的原因。给 UI 用：
/// 静默的降级会被当成 bug（「我点了防御它怎么不退」），必须能显示出来。
/// </summary>
public enum StrategyDowngrade
{
    /// <summary>按玩家所选档位正常生效。</summary>
    None = 0,
    /// <summary>辅助型不进进攻档，已降为标准。</summary>
    SupportRole = 1,
    /// <summary>Reload 过短，进攻档压不出收益，已降为标准。</summary>
    ReloadTooShort = 2,
    /// <summary>防御型仍处在防御档（保留触发率加成），但不执行后撤。</summary>
    FrontlineNoRetreat = 3,
    /// <summary>带驱动型被动（如 Practician），进攻档的追击永远会被驱动打断，已降为标准。</summary>
    AnimationDriven = 4,
}

/// <summary>
/// 战术系统（精英单位的「标准 / 防御 / 进攻」实时切换）的全部可调数值。
/// 规矩和 <see cref="CareerCounterConfig"/> 一样：要调手感只改这个类，别去各处翻字面量。
///
/// 三档的设计轴：
///   标准 —— 零风险基线，什么都不改。混编队（既有控场旗舰又有肉搏输出）的最优解。
///   防御 —— 脱离接触：后撤拉开距离 + 附带效果触发率上调。拿输出节奏换生存与控场。
///   进攻 —— 保持接触：压缩充能 + 被击退后追击回位并补偿充能。拿控场换输出节奏。
///
/// 数值是 static 字段而非 const，方便实测时在调试器/控制台里直接改了看体感。
/// 档位 id 必须是 const：switch 的 case 标签要求编译期常量。
/// </summary>
public static class StrategyConfig
{
    /* ====== 档位标识 ====== */

    public const int Standard = 0;
    public const int Defense = 1;
    public const int Offense = 2;

    /// <summary>
    /// 当前档位的存储键。已不再用于运行时读写（见 <see cref="StrategyState"/>），
    /// 保留常量只为了旧存档里可能还残留这个键，将来要清理时有个引用点。
    /// </summary>
    public const string StrategyKey = "Strategy";

    /* ====== 防御档 ====== */

    /// <summary>
    /// 防御档的附带效果触发率倍率。
    /// 注意它对 probability=100 的效果是无效增益（99 个精英的 57 条 characterEffects 里有 24 条是 100%），
    /// 所以防御档在控场旗舰身上的价值几乎全部来自后撤本身，而不是这个 1.2。
    /// </summary>
    public static float DefenseEffectFactor = 1.2f;

    /// <summary>后撤的目标距离：退到最近目标处于 RetreatStandoffRatio × DetectionRange 为止。</summary>
    public static float RetreatStandoffRatio = 0.9f;

    /// <summary>后撤时的移动速度倍率。</summary>
    public static int RetreatSpeedScale = 2;

    /* ====== 进攻档（③ 落地时启用，目前 PassiveTactic 仍走旧实现） ====== */

    /// <summary>
    /// 进攻档的附带效果触发率倍率。
    /// 只动触发概率，绝不动 duration：效果时长是角色的标志性能力，极端例子见 <see cref="Wrap"/>——
    /// 它的 duration 里含固定 62 帧的进出场开销且会在 EffectInitializer 里重算，
    /// 缩时长等于改变角色形态，而不只是削弱强度。
    /// </summary>
    public static float OffenseEffectFactor = 0.67f;

    /// <summary>
    /// 进攻档的充能倍率，经 <c>Character.SetReloadScale</c> 生效，不写 Reload 本身。
    /// 0.85 是待实测的占位值。注意本作 atkDuration 很大（20~244 帧），
    /// 它只压缩 Reload 段，实际攻速增益约 ×1.00~×1.12，不是 ×1.18。
    /// </summary>
    public static float OffenseReloadScale = 0.85f;

    /// <summary>
    /// 进攻档的准入门槛。Reload 低于此值时 OffenseReloadScale 省不下 6 帧（0.2 秒），
    /// 单位只会白吃 OffenseEffectFactor 的控场衰减——99 个精英里有 33 个落在这条线下，
    /// 其中 17 个带控场效果（如 50000：100% stop、Reload 0、atkDuration 201），对它们进攻档是纯负面。
    /// 这类单位请求进攻档时直接降级为标准档，不给玩家留陷阱选项。
    /// </summary>
    public static int OffenseMinReload = 40;

    /// <summary>
    /// 追击成功回位后返还的充能，按 Reload 的比例给，并夹紧到 Reload 上限
    /// （夹紧是必须的：等充能期间连吃两次击退就能攒出满充能，那会让「重度骚扰」反而变成进攻档的最优场景）。
    /// </summary>
    public static float OffenseRefundRatio = 0.5f;

    /// <summary>追击时的移动速度倍率（合速度）。角色本身在非站位状态下已经以 1× 向前走，
    /// 协程里只补 (PursuitSpeedScale - 1) 的差额。</summary>
    public static float PursuitSpeedScale = 1.5f;

    /// <summary>追击的最长帧数兜底：被 Slow 压到 realSpeed=1 时不至于挂死协程。</summary>
    public static int PursuitMaxFrames = 180;

    /// <summary>
    /// 追击至少要持续这么多帧才算「真被推出去过」，否则不给充能返还。
    /// 必须有这条下限：<c>PerformKB</c> 结束时会 <c>Targets.Clear()</c>，
    /// 而 <c>CharacterTargetManager</c> 每 2 帧才重建一次目标表，
    /// 所以「原地被震一下」也会跑进追击协程几帧。不设下限的话，
    /// 返还就变成了「只要被击退就白送半个周期」。
    /// </summary>
    public static int PursuitMinFrames = 15;

    /// <summary>档位合法性收敛，避免存储被写脏时 switch 落到 default 什么都不做。</summary>
    public static int Clamp(int strategy) => Mathf.Clamp(strategy, Standard, Offense);
}
