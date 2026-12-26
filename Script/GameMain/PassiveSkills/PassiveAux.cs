using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class Aux_MaxDMGBlock : PassiveSkill
{
    /// <summary>若单次伤害高于 intensity（D-阈值），该次伤害无效。</summary>
    public override void OnBeforeTakeDamage(Character character, ref float DMG, List<AttackType> atkTypes)
    {
        if (DMG > intensity) DMG = 0;
    }
}

public class Aux_MinDMGBlock : PassiveSkill
{
    /// <summary>若单次伤害低于 intensity（D+阈值），该次伤害无效。</summary>
    public override void OnBeforeTakeDamage(Character character, ref float DMG, List<AttackType> atkTypes)
    {
        if (DMG < intensity) DMG = 0;
    }
}

/// <summary>
/// hd / hD 关卡限制的一部分：本单位的普通攻击（伤害>0）仅对自身造成等量的无属性真实伤害，
/// 不再命中其他目标。将 ref dmg 置 0 即可阻断对他人的伤害（无额外分配，性能最优）。
/// 多段攻击的后续段会标 DoNotTriggerAbilities，用来避免暴击/波动重复触发；这一击仍要改写成自伤。
/// </summary>
public class Aux_SelfDamage : PassiveSkill
{
    public override bool AppliesWhenAbilitiesSuppressed => true;

    public override void OnAttacking(Character character, ref float dmg, ref List<AttackType> types)
    {
        if (character == null) return;
        if (dmg <= 0f) return; // 仅拦截正伤害攻击；治愈（负伤害）交给 Aux_HealDamage
        float selfDamage = dmg;
        dmg = 0f; // 该次攻击对其他目标造成 0 伤害
        character.ReceiveAttack(character, selfDamage, null, null, null, null, null, null);
    }
}

/// <summary>
/// hd / hD 关卡限制的一部分：本单位每施展一次治愈技能（伤害&lt;0），对敌方直接造成 intensity 点伤害。
/// probability &gt; 0 表示对全体敌人（含基地）造成群体伤害；否则只对最前方的敌人造成单体伤害。
/// </summary>
public class Aux_HealDamage : PassiveSkill
{
    private static readonly List<Character> targetBuffer = new List<Character>(32);

    public override void OnAttacking(Character character, ref float dmg, ref List<AttackType> types)
    {
        if (character == null) return;
        if (dmg >= 0f) return; // 仅在治愈（负伤害）时触发
        float damage = intensity;
        if (damage <= 0f) return;

        CharacterTargetManager mgr = CharacterTargetManager.Instance;
        if (probability > 0)
        {
            int count = mgr.FillOpponentsWithBase(character, targetBuffer);
            for (int i = 0; i < count; i++)
            {
                Character t = targetBuffer[i];
                if (t == null) continue;
                t.ReceiveAttack(character, damage, null, null, null, null, null, null);
            }
            targetBuffer.Clear();
        }
        else
        {
            Character front = mgr.GetFrontmostOpponent(character);
            if (front != null) front.ReceiveAttack(character, damage, null, null, null, null, null, null);
        }
    }
}

/// <summary>
/// 死亡标记。挂着这个状态的角色一旦真死，就在尸体位置炸出一发<b>对方阵营</b>的爆波。
/// 爆波伤害 = 死者的硬度（maxHealth / max(1, KB)，即「掉一格血条要吃多少伤」），
/// 爆炸级别 = 施加者填的 intensity。
/// <para>
/// probability 的语义是「这次攻击能否挂上死亡标记」，在 characterEffects 的施加阶段就已经判完了；
/// 挂上了就一定会炸，所以这里不再判一次。
/// </para>
/// <para>
/// 判死只认 <see cref="PassiveSkill.OnFinalDead"/>（Dead() 里即将 Destroy 的那一刻），
/// 而不是 OnDead：后者只在 KB 死亡路径里发，会漏掉 Aux_OneHit、OneOff 自爆、
/// 基地被破的连坐这些死法；而变身（ChangePhase 自己 Destroy 不走 Dead()）
/// 和僵尸复活（只回血）都不会误触发。
/// </para>
/// </summary>
public class Aux_DeathMark : PassiveSkill
{
    public override void OnFinalDead(Character character)
    {
        if (character == null) return;

        character.EM?.InstantiateBattleObject("doomed", character.transform.position.x, character.transform.position.y);

        // 纯伤害、对方阵营、原地爆炸（dis = 0，所以 ExplodeUnit 里的朝向符号不起作用）。
        // 传空 traits 的后果是打敌人时 matchedTraits 为 false：伤害照落，
        // 但不吃超伤/抗伤、不附带 debuff。「硬度转伤害」正该是这种干净的固定伤害。
        // 注意基地对 explosion 有 100% 抗性（BaseResist），所以炸不到基地——这是故意的，
        // 否则敌人死在基地前会直接轰基地。
        character.Explode_Attack(
            intensity,
            0,
            character.GetHardness(),
            null,
            null,
            oppositeFaction: true,
            pureDamage: true);
    }
}
public class Aux_InvisibleShow : PassiveSkill
{
    private Transform ct;
    private float originalPosY;
    private static int invisible_posY = -1000;
    private bool tracked = false;
    private bool hitNotHeal;
    public override void OnDeployUnit(Character character)
    {
        ct = character.transform;
        originalPosY = ct.position.y;
        ct.position = new Vector2(ct.position.x, invisible_posY);
        character.RefreshStartPos();
    }
    public override void OnBeforeTakeDamage(Character character, ref float DMG, List<AttackType> atkTypes)
    {
        hitNotHeal = DMG >= 0f;
    }
    public override void OnAfterTakeDamage(Character character, Character attacker)
    {
        if (!hitNotHeal || tracked || ct == null) return;
        if (attacker == null || IsBaseAttacker(attacker)) return;
        ct.position = new Vector2(ct.position.x, originalPosY);
        character.RefreshStartPos();
        tracked = true;
    }

    private static bool IsBaseAttacker(Character attacker)
    {
        if (attacker is CatBase || attacker is DogeBase || attacker is CannonUnit) return true;
        return attacker.HasAbility(AbilityName.BaseCharacter);
    }
}
public class Aux_OneHit : PassiveSkill
{
    private bool pendingPositiveDamage = false;
    private bool triggered = false;

    public override void OnBeforeTakeDamage(Character character, ref float DMG, List<AttackType> atkTypes)
    {
        if (triggered)
        {
            if (DMG > 0f) DMG = 0f;
            return;
        }

        pendingPositiveDamage = DMG > 0f;
    }

    public override void OnAfterTakeDamage(Character character, Character attacker)
    {
        if (!pendingPositiveDamage || triggered || character == null) return;

        pendingPositiveDamage = false;
        triggered = true;
        if (character.GetHealth() <= 0)
        {
            character.SetHealth(1);
        }

        character.RemovePassiveEffect(this);
        character.StartCoroutine(OneHitDeathFlight(character));
    }

    private IEnumerator OneHitDeathFlight(Character character)
    {
        if (character == null) yield break;

        character.SetExternalAnimControl(true);
        CharacterTargetManager.Instance.SetCharacterUndetectable(character, true);
        character.RemoveAllTarget();
        character.SwitchAnimation(3);
        FreezeCharacterAnimation(character);

        float durationSeconds = UnityEngine.Random.Range(0.5f, 2f);
        float totalRotation = UnityEngine.Random.Range(360f, 1080f) * (UnityEngine.Random.value > 0.5f ? 1f : -1f);
        //Transform visual = character.transform.childCount > 0 ? character.transform.GetChild(0) : character.transform;
        Transform visual = character.transform;
        Vector3 startPosition = visual.position;
        Vector3 endPosition = GetOffscreenTarget(startPosition);
        Vector3 startScale = visual.localScale;
        Vector3 endScale = GetEndScale(startScale, endPosition.y >= startPosition.y);
        float startRotationZ = visual.eulerAngles.z;

        float elapsed = 0f;
        while (elapsed < durationSeconds && character != null && visual != null)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / durationSeconds);
            visual.position = Vector3.Lerp(startPosition, endPosition, t);
            float currentRotationZ = startRotationZ + totalRotation * t;
            visual.rotation = Quaternion.Euler(0f, 0f, currentRotationZ);
            visual.localScale = Vector3.Lerp(startScale, endScale, t);
            yield return null;
        }

        if (character == null || visual == null) yield break;

        visual.position = endPosition;
        visual.rotation = Quaternion.Euler(0f, 0f, startRotationZ + totalRotation);
        visual.localScale = endScale;
        character.transform.position = visual.position;
        CharacterTargetManager.Instance.SetCharacterUndetectable(character, false);
        character.Dead();
    }

    private static void FreezeCharacterAnimation(Character character)
    {
        if (character == null) return;

        Transform visual = character.transform.childCount > 0 ? character.transform.GetChild(0) : null;
        AnimationDisplayer animationDisplayer = visual != null
            ? visual.GetComponent<AnimationDisplayer>()
            : character.GetComponentInChildren<AnimationDisplayer>();
        if (animationDisplayer != null)
        {
            animationDisplayer.SetAnimationSpeed(0);
        }

        Animator animator = character.GetComponentInChildren<Animator>();
        if (animator != null)
        {
            animator.speed = 0f;
        }
    }

    private static Vector3 GetOffscreenTarget(Vector3 startPosition)
    {
        Camera camera = Camera.main;
        if (camera == null)
        {
            Vector2 fallbackDirection = UnityEngine.Random.insideUnitCircle;
            if (fallbackDirection.sqrMagnitude < 0.01f) fallbackDirection = Vector2.up;
            fallbackDirection.Normalize();
            return startPosition + new Vector3(fallbackDirection.x * 18f, fallbackDirection.y * 10f, 0f);
        }

        Vector2 direction = UnityEngine.Random.insideUnitCircle;
        if (direction.sqrMagnitude < 0.01f)
        {
            direction = new Vector2(UnityEngine.Random.value > 0.5f ? 1f : -1f, UnityEngine.Random.value > 0.5f ? 1f : -1f);
        }
        direction.Normalize();

        Vector3 viewportPosition = camera.WorldToViewportPoint(startPosition);
        float viewportX = direction.x >= 0f ? 1.25f : -0.25f;
        float viewportY = direction.y >= 0f ? 1.25f : -0.25f;
        float depth = Mathf.Max(0.01f, viewportPosition.z);
        Vector3 target = camera.ViewportToWorldPoint(new Vector3(viewportX, viewportY, depth));
        target.z = startPosition.z;
        return target;
    }

    private static Vector3 GetEndScale(Vector3 startScale, bool isFlyingUpward)
    {
        if (isFlyingUpward)
        {
            return new Vector3(
                ScaleAxis(startScale.x, 0.33f),
                ScaleAxis(startScale.y, 0.33f),
                ScaleAxis(startScale.z, 1f));
        }

        return new Vector3(
            ScaleAxis(startScale.x, 2f),
            ScaleAxis(startScale.y, 2f),
            ScaleAxis(startScale.z, 1f));
    }

    private static float ScaleAxis(float value, float multiplier)
    {
        float sign = value < 0f ? -1f : 1f;
        return sign * Mathf.Max(0f, Mathf.Abs(value) * multiplier);
    }
}

/// <summary>
/// PU 关卡限制的本体：挂着这条被动的猫咪<b>整局不得死亡</b>，一旦真的死透，猫咪基地跟着一起爆，
/// 关卡判负。<see cref="LevelProtectUnitSummoner"/> 只负责到点把单位放出来，保护逻辑全在这里。
/// <para>
/// 判死只认 <see cref="PassiveSkill.OnFinalDead"/>（Dead() 里即将 Destroy 的那一刻）：
/// KB 阵亡、Aux_OneHit、OneOff 自爆、基地被破时的连坐都会走到；
/// 僵尸复活（只回血不进 Dead）和变身（ChangePhase 自己 Destroy 旧对象）都不会误判，
/// 后者由 <see cref="TransferFrom"/> 把本被动接到后继者身上。
/// </para>
/// </summary>
public class Aux_ProtectUnitRule : PassiveSkill
{
    private const string CatBaseObjectName = "CatBase";

    public static void EnsureOn(Character character)
    {
        if (character == null || character.GetPassive<Aux_ProtectUnitRule>() != null) return;
        AbilityInstaller.Install(character, new CharacterAbility { name = AbilityName.Aux_ProtectUnit });
    }

    /// <summary>变身不算死：在旧对象被销毁之前把保护状态接到后继者身上。</summary>
    public static void TransferFrom(Character source, Character target)
    {
        if (source == null || target == null) return;
        if (source.GetPassive<Aux_ProtectUnitRule>() == null) return;
        EnsureOn(target);
    }

    public override void OnFinalDead(Character character)
    {
        // 胜负已定之后闭嘴。基地先被打爆的那条路径会顺手杀光所有猫（含本单位），
        // 那一下绝不能再倒回去碰基地；CatBase.ForceDefeat 自己也有 isBaseDefeated 早退兜底。
        LevelController levelController = character != null ? character.levelController : null;
        if (levelController != null && levelController.IsBattleConcluded) return;

        CatBase catBase = FindCatBase();
        if (catBase == null)
        {
            Debug.LogError("[Aux_ProtectUnitRule] CatBase not found; protect unit death cannot be linked.");
            return;
        }
        catBase.ForceDefeat();
    }

    private static CatBase FindCatBase()
    {
        GameObject catBaseObject = GameObject.Find(CatBaseObjectName);
        return catBaseObject != null ? catBaseObject.GetComponent<CatBase>() : null;
    }
}

/// <summary>
/// 不攻击敌方基地：只打普通敌人。<see cref="CharacterTargetManager"/> 发 BaseTarget 的那一步
/// 会读 <see cref="Character.IgnoreBaseTarget"/> 直接跳过，所以本单位的 BaseTarget 恒为 null
/// —— 单体攻击的 FindNearest 不会选中塔，攻击姿态判定也不会因为塔进了射程就开打。
/// 通用能力，不是狙击手专属。
/// </summary>
public class Aux_IgnoreBase : PassiveSkill
{
    public override void OnAddingAbility(Character character)
    {
        if (character == null) return;
        character.SetIgnoreBaseTarget(true);
    }
}

/// <summary>
/// 命中附带击退（<see cref="KB_Type.pushBack"/>，即大炮零号那种小幅推开）。
/// 走 OnAfterAttack + GetLastAttackHitTargets，所以只作用于本次真正打到的目标，
/// 群攻单位会对每个命中目标各推一次。
/// <para>
/// probability 为 0 时视为必定触发（数据没填 = 100%），填了就按百分比掷骰。
/// 判定对整次攻击掷一次，不是每个目标各掷一次。
/// </para>
/// 不走 data 的 characterEffects：那条路是 <see cref="EffectName.knockback"/>，
/// 位移按 240×duration 算，跟这里要的定长小推不是一回事。
/// </summary>
public class Aux_Pushback : PassiveSkill
{
    public override void OnAfterAttack(Character character, float dmg, List<CharacterEffect> ces, List<AttackType> types)
    {
        if (character == null) return;
        if (probability > 0 && !Triggered()) return;

        IReadOnlyList<Character> hitTargets = character.GetLastAttackHitTargets();
        for (int i = 0; i < hitTargets.Count; i++)
        {
            Character target = hitTargets[i];
            if (target == null) continue;
            // StartKBCoroutine 自带闸门：目标正在 KB 中、或 Speed==0 且没被打死的单位（塔、
            // 固定炮台）会原样返回，这里不用再判。
            target.StartKBCoroutine(KB_Type.pushBack);
        }
    }
}
