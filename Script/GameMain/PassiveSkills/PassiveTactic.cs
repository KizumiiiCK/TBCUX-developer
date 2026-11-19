using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class AffectByStrategy : PassiveSkill
{
    /// <summary>触发源。追击只允许从「挨击退」进入，所以应用档位时必须知道是谁把它叫起来的。</summary>
    private enum Trigger { Deploy, FinishAttack, AfterKB, StanceSwitch }

    /// <summary>后撤和追击是互斥的移动行为，共用一个句柄，开新的之前一定先停旧的。</summary>
    private Coroutine moveRoutine;

    public override void OnDeployUnit(Character character) => ApplyStrategy(character, Trigger.Deploy);
    public override void OnFinishAttack(Character character) => ApplyStrategy(character, Trigger.FinishAttack);
    public override void OnAfterKB(Character character) => ApplyStrategy(character, Trigger.AfterKB);
    public override void OnDead(Character character) => StopMove(character);

    /// <summary>
    /// 玩家切档时由 <see cref="StrategyState"/> 推过来的即时重刷。
    /// 不走 AfterKB，所以不会凭空起追击；但切到防御档会立刻开始后撤，这正是「实时」该有的样子。
    /// </summary>
    public void Reapply(Character character) => ApplyStrategy(character, Trigger.StanceSwitch);

    /// <summary>
    /// 请求档位 → 实际生效档位。所有「这个单位不适合这档」的判断都收敛在这一处，
    /// 以后 UI 要显示生效档位与降级原因也读它，不要在别处再写一份。
    /// 注意防御档的「肉盾不后撤」不在这里降级：它仍然是防御档（保留 DefenseEffectFactor），
    /// 只是不执行后撤行为，见 <see cref="IsFrontline"/> 的使用点。
    /// </summary>
    public static int Resolve(Character character, int requested) => Resolve(character, requested, out _);

    /// <inheritdoc cref="Resolve(Character,int)"/>
    public static int Resolve(Character character, int requested, out StrategyDowngrade reason)
    {
        reason = StrategyDowngrade.None;
        if (character == null) return StrategyConfig.Standard;
        if (requested == StrategyConfig.Offense)
        {
            // 辅助（奶妈/增益）不适合追击，也不应该靠压缩充能来放大治疗量。
            if (IsSupport(character))
            {
                reason = StrategyDowngrade.SupportRole;
                return StrategyConfig.Standard;
            }
            // 进攻档的收益全部来自压缩 Reload：Reload 太短就压不出东西，
            // 只会白吃 OffenseEffectFactor 的控场衰减。这类单位直接降级，不给玩家留陷阱选项。
            if (character.GetReload() < StrategyConfig.OffenseMinReload)
            {
                reason = StrategyDowngrade.ReloadTooShort;
                return StrategyConfig.Standard;
            }
            // 带驱动型被动的单位拿不到进攻档的正收益，见 <see cref="HasAnimationDrive"/>。
            if (HasAnimationDrive(character))
            {
                reason = StrategyDowngrade.AnimationDriven;
                return StrategyConfig.Standard;
            }
        }
        else if (requested == StrategyConfig.Defense && IsFrontline(character))
        {
            // 档位不变（保留 DefenseEffectFactor），只是不执行后撤。
            reason = StrategyDowngrade.FrontlineNoRetreat;
        }
        return requested;
    }

    /// <summary>防御型：墙单位后撤一步就是放线，所以它们在防御档只吃数值、不执行后撤。</summary>
    private static bool IsFrontline(Character character) =>
        character != null && character.career != null && character.career.Deffender;

    /// <summary>
    /// 辅助型。注意 career 是克制矩阵的标签、不是角色定位标签，
    /// 以后若出现误判（现有 2 只 Warrior|Practician 的治疗单位就漏在外面），
    /// 应该在 CharacterData 加一个显式的 tacticPolicy 字段，把 career 降为默认推断。
    /// </summary>
    private static bool IsSupport(Character character) =>
        character != null && character.career != null && character.career.Supporter;

    /// <summary>
    /// 带驱动型被动（AnimationDrivingPassive：Practician / ZombieDiveAddon）。
    ///
    /// 这类单位拿不到进攻档的正收益，因为两者正好抢同一个钩子：
    /// strategic 是 IsEliteUnit 时硬塞在数据 abilities 之前装的（CharacterLifeCycle），
    /// 所以 AffectByStrategy 恒先于 Practician 分发。OnAfterKB 里顺序是：
    /// 本被动先 StartMove(Pursue) → Practician.SpecialAttack 后起驱动并置 externalAnimControl
    /// → 下一帧 Pursue 的 ShouldAbortMove 为真、直接 yield break。
    /// 而 Practician.OnAfterKB 是无条件放特殊攻击的（不看 stack），于是「被击退后追击
    /// + 充能返还」这条唯一的正收益对它们永远不会生效，只剩下 0.67 的控场衰减。
    ///
    /// 这是承认的设计取舍：不去动 Practician 自身手感（改它会溢出到 13 个非精英单位），
    /// 也不给驱动打断的追击发安慰奖，而是直接把这类单位挡在进攻档外，
    /// 和 Reload 太短的处理一致——不留「看起来有收益实际没有」的选项。
    /// 当前命中：30471 / 30472（50001 已被 Reload&lt;40 先挡下）。
    /// </summary>
    private static bool HasAnimationDrive(Character character) =>
        character != null && character.GetPassive<AnimationDrivingPassive>() != null;

    private void ApplyStrategy(Character character, Trigger trigger)
    {
        if (character == null) return;
        switch (Resolve(character, StrategyState.Current))
        {
            case StrategyConfig.Defense:
                character.SetSkillFactor(StrategyConfig.DefenseEffectFactor);
                character.SetReloadScale(1f);
                ResetStanceRange(character);
                if (character.IsExternalAnimControlled() || character.IsOnKB()) break;
                if (IsFrontline(character)) { StopMove(character); break; }
                if (character.Targets.Count > 0) StartMove(character, Retreat(character));
                break;

            case StrategyConfig.Offense:
                character.SetSkillFactor(StrategyConfig.OffenseEffectFactor);
                character.SetReloadScale(StrategyConfig.OffenseReloadScale);
                // 不再前压：按比例砍索敌距离对慢速长射程单位是巨额时间成本（940/速4 要多走 11.8 秒），
                // 对高速近战又几乎无感，收益和代价正好给反了。
                ResetStanceRange(character);
                if (trigger != Trigger.AfterKB) { StopMove(character); break; }
                if (character.IsExternalAnimControlled() || character.IsOnKB()) break;
                StartMove(character, Pursue(character));
                break;

            default:
                character.SetSkillFactor(1f);
                character.SetReloadScale(1f);
                ResetStanceRange(character);
                StopMove(character);
                break;
        }
    }

    /// <summary>
    /// 切档重刷有可能落在攻击动画中间，而攻击段用的是 atkInfos[step].ATKRange；
    /// 这时候复位索敌范围会改掉这一击的命中范围。攻击结束时 FinishAttack 本来就会复位，
    /// 所以直接跳过即可。（旧的三个触发点都不在攻击中，ExitAttack 是先置 onATK=false 再发钩子的。）
    ///
    /// 驱动型被动（AnimationDrivingPassive，如 Practician）同样要排除，而且光看 onATK 是拦不住的：
    /// 驱动开始前 ExitAttack 已经把 onATK 置 false，但 DriveRoutine 里自己改了范围
    /// （Practician 改成 |intensity|，30471 是 820，比它自己的 DetectionRange=415 大一倍，这是特殊攻击的卖点）。
    /// 此时复位会把范围按回 415 并立刻 RefreshTargetsForCharacter，直接削掉这一击的覆盖。
    /// 驱动期的范围归驱动管，OnDriveEnd 本来就会复位。
    /// </summary>
    private static void ResetStanceRange(Character character)
    {
        if (character.IsOnAttack() || character.IsExternalAnimControlled()) return;
        character.ResetAttackRangeToDetection();
    }

    /// <summary>
    /// 后撤/追击都是「每帧 Translate 一次」的协程，同时跑两个就是双倍速度。
    /// 攻击结束（OnFinishAttack）和挨击退（OnAfterKB）在时间上很容易挨着，
    /// 所以起新的之前先停掉旧的——重启也比忽略合理，新一轮该按当下的目标重新算。
    /// </summary>
    private void StartMove(Character character, IEnumerator routine)
    {
        if (character == null) return;
        StopMove(character);
        moveRoutine = character.StartCoroutine(routine);
    }

    private void StopMove(Character character)
    {
        if (moveRoutine == null) return;
        // 角色已销毁时协程早就随对象停了，此时 StopCoroutine 会抛异常，只清句柄。
        if (character != null) character.StopCoroutine(moveRoutine);
        moveRoutine = null;
    }

    private IEnumerator Retreat(Character character)
    {
        // 多个出口，用 finally 统一清句柄（只带 finally 的 try 里允许 yield）。
        try
        {
            if (ShouldAbortMove(character)) yield break;
            GameObject nearest = character.FindNearest();
            if (nearest == null) yield break;
            float nearestpoint = nearest.transform.position.x;
            yield return new WaitForFixedUpdate();
            if (ShouldAbortMove(character)) yield break;
            character.SwitchAnimation(0);

            while (!ShouldAbortMove(character)
                && (nearestpoint + character.DetectionRange / 100f * StrategyConfig.RetreatStandoffRatio) > character.transform.position.x)
            {
                character.transform.Translate(new Vector2(character.TBCspeedTranslator(StrategyConfig.RetreatSpeedScale * character.GetRealSpeed()) * Time.deltaTime, 0));
                yield return new WaitForFixedUpdate();
            }
        }
        finally
        {
            moveRoutine = null;
        }
    }

    /// <summary>
    /// 追击：被击退后，用等充能的空档把被推掉的距离走回来，回位后补一笔充能。
    /// 和后撤是镜像行为，但有四处不同：
    /// 1) 追击期间角色本来就在以 1× 向前走（非站位状态下 UpdateAnimation 自己 Translate），
    ///    所以这里只补 (PursuitSpeedScale - 1) 的差额；而后撤期间角色是站着等充能的，那边才是全额。
    /// 2) 终止条件是「重新进入攻击站位」，不是后撤那种距离镜像——否则目标死了会一路追到底。
    /// 3) Speed 0 的单位（数据里确实存在）永远走不到终点，必须直接返回，否则协程挂死。
    /// 4) 只有真的追足 PursuitMinFrames 才返还充能，原因见 StrategyConfig.PursuitMinFrames。
    /// 方向写死为 -x：战术能力只装在猫方精英身上（IsEliteUnit 要求 IsCat），和 Retreat 的 +x 对称。
    /// </summary>
    private IEnumerator Pursue(Character character)
    {
        try
        {
            if (ShouldAbortMove(character)) yield break;
            if (character.GetRealSpeed() <= 0) yield break;
            yield return new WaitForFixedUpdate();

            int frames = 0;
            while (!ShouldAbortMove(character)
                && !character.IsInAttackStance()
                && frames < StrategyConfig.PursuitMaxFrames)
            {
                float extraSpeed = character.TBCspeedTranslator(character.GetRealSpeed()) * (StrategyConfig.PursuitSpeedScale - 1f);
                character.transform.Translate(new Vector2(-extraSpeed * Time.deltaTime, 0));
                frames++;
                yield return new WaitForFixedUpdate();
            }
            if (frames >= StrategyConfig.PursuitMinFrames && !ShouldAbortMove(character)) RefundReload(character);
        }
        finally
        {
            moveRoutine = null;
        }
    }

    /// <summary>
    /// 追击成功回位后的充能补偿。上限夹紧到 EffectiveReload（那才是「满充能」线，不是裸 Reload）：
    /// 不夹紧的话，等充能期间连吃两次击退就能攒出满充能，
    /// 「重度骚扰」反而会变成进攻档的最优场景，和设计意图恰好相反。
    /// </summary>
    private static void RefundReload(Character character)
    {
        int full = character.EffectiveReload;
        if (full <= 0) return;
        int refund = Mathf.RoundToInt(full * StrategyConfig.OffenseRefundRatio);
        character.SetRealReload(Mathf.Min(full, character.GetRealReload() + refund));
    }

    private static bool ShouldAbortMove(Character character)
    {
        return character == null || character.IsExternalAnimControlled() || character.IsOnKB();
    }
}
public class Supporter : PassiveSkill
{
}

public class Ghost : PassiveSkill
{
    public override void OnAddingAbility(Character character) => Apply(character);
    public override void OnDeployUnit(Character character) => Apply(character);

    private void Apply(Character character)
    {
        if (character == null) return;
        character.SetAttackStartMinTargets(probability);
    }
}
public class SelfSlowDebuff : SelfPermanentDebuffBase
{
    protected override void ApplyDebuff(Character character, int durationFrames)
    {
        EffectInstaller.Inflict(character.gameObject, EffectName.slow, durationFrames, 0);
    }
}

public class SelfWeakenDebuff : SelfPermanentDebuffBase
{
    protected override void ApplyDebuff(Character character, int durationFrames)
    {
        EffectInstaller.Inflict(character.gameObject, EffectName.weaken, durationFrames, intensity);
    }
}

public class SelfLacerateDebuff : SelfPermanentDebuffBase
{
    protected override void ApplyDebuff(Character character, int durationFrames)
    {
        EffectInstaller.Inflict(character.gameObject, EffectName.lacerate, durationFrames, 0);
    }
}

public class SelfDeathmarkDebuff : SelfPermanentDebuffBase
{
    protected override void ApplyDebuff(Character character, int durationFrames)
    {
        // intensity 透传：新语义下它是死亡爆波的级别（爆炸次数）。
        // 写死 0 会被 ExplodeUnit 的 Mathf.Max(1, level) 夹成 1 次，策划就没有调节杠杆了。
        // 同族的 SelfWeakenDebuff 也是这么透传的。
        EffectInstaller.Inflict(character.gameObject, EffectName.deathmark, durationFrames, intensity);
    }
}
public class ExtraMoney : PassiveSkill
{
    public override void OnAfterAttack(Character character, float dmg, List<CharacterEffect> ces, List<AttackType> types)
    {
        IReadOnlyList<Character> hits = character.GetLastAttackHitTargets();
        for (int i = 0; i < hits.Count; i++)
        {
            EnemyCharacter enemy = hits[i] as EnemyCharacter;
            if (enemy != null && enemy.GetHealth() <= 0f) enemy.MarkDoubleKillMoney();
        }
    }
}

public class TimeWraper_Enemy : PassiveSkill
{
    private const string TimeWrapperEffectName = "timeWrapper";
    private const float SageReductionScale = 0.3f;

    public override void OnAfterAttack(Character character, float dmg, List<CharacterEffect> ces, List<AttackType> types)
    {
        if (character == null || !Triggered()) return;
        IReadOnlyList<Character> hitTargets = character.GetLastAttackHitTargets();
        for (int i = 0; i < hitTargets.Count; i++)
        {
            Character target = hitTargets[i];
            if (target == null || !target.IsCat()) continue;
            UnitDeployer deployer = target.levelController != null
                ? target.levelController.FindCatDeployer(target)
                : null;
            if (deployer == null) continue;
            int reduce = deployer.CooldownFrames * duration / 100;
            if (target.subtraits != null && target.subtraits.Sage)
                reduce = Mathf.RoundToInt(reduce * SageReductionScale);
            if (!deployer.ReduceRecovery(reduce)) continue;
            PlayTimeWrapperEffect(target);
        }
    }

    public static void PlayTimeWrapperEffect(Character character)
    {
        if (character == null || character.EM == null) return;
        Vector3 pos = character.transform.position;
        character.EM.InstantiateBattleObject(TimeWrapperEffectName, pos.x, pos.y);
    }
}

public class TimeWrapper_Cat : PassiveSkill
{
    public void OnPlacedByDeployer(UnitDeployer deployer, Character character)
    {
        if (deployer == null || probability <= 0) return;
        if (!deployer.ApplyCatTimeWrapperBonus(probability, duration)) return;
        TimeWraper_Enemy.PlayTimeWrapperEffect(character);
    }
}
public class ClearDebuffs : PassiveSkill
{
    public override void OnAfterAttack(Character character, float dmg, List<CharacterEffect> ces, List<AttackType> types)
    {
        if (character == null) return;
        if (!Triggered()) return;

        IReadOnlyList<Character> hitTargets = character.GetLastAttackHitTargets();
        for (int i = 0; i < hitTargets.Count; i++)
        {
            ClearNegativeDebuffs(hitTargets[i]);
        }
    }

    private static void ClearNegativeDebuffs(Character target)
    {
        if (target == null) return;
        E[] effects = target.GetComponents<E>();
        for (int i = 0; i < effects.Length; i++)
        {
            E effect = effects[i];
            if (effect == null) continue;
            if (effect.GetEffectName() == EffectName.deathmark) continue;
            UnityEngine.Object.Destroy(effect);
        }
    }
}
