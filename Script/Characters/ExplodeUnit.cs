using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// 爆炸波。和 WaveUnit / SurgeUnit 一样是独立注册的弹幕单位，不挂在发起者下面，
/// 所以发起者当场消失也不影响后续判定。
///
/// 节奏（每一次爆炸 40 帧）：
///   动画 0 播 PrepFrames(10) 帧做前摇，期间不判定；
///   切到动画 1，在其局部第 1 / 11 / 21 帧各判定一次，
///   伤害 100% / 50% / 30%，范围 ±75 / ±175 / ±275；
///   动画 1 共 AttackFrames(30) 帧，走完算一次爆炸结束。
/// explode_level（被动的 duration）就是重复上面这一整套的次数。
///
/// 三次判定<b>刻意不做去重</b>：范围逐级向外扩张，站在爆心的目标会吃满三下（合计 180%），
/// 外围的只挨到最后一下。这正是「越靠近爆心伤害越高」的来源，
/// 所以这里跟 SurgeUnit 一样不维护 attackedTargets（那是 WaveUnit 的单次命中语义）。
/// </summary>
public class ExplodeUnit : Character
{
    protected override TargetRegistrationKind RegistrationKind => TargetRegistrationKind.Projectile;

    /// <summary>爆炸次数，即动画 1 的播放次数。</summary>
    public int explode_level = 1;
    /// <summary>生成位置相对发起者的偏移，世界单位（外部传进来的是 1/100，这里已经除过）。</summary>
    public float distance = 1;

    /// <summary>动画 0 的前摇帧数，期间不判定。</summary>
    private const int PrepFrames = 10;
    /// <summary>动画 1 的总帧数。</summary>
    private const int AttackFrames = 30;
    /// <summary>三次判定在动画 1 里的局部帧号。</summary>
    private static readonly int[] HitFrames = { 1, 11, 21 };
    /// <summary>三次判定的伤害倍率，与 HitFrames 一一对应。</summary>
    private static readonly float[] HitScales = { 1f, 0.5f, 0.3f };
    /// <summary>三次判定的半径（对称范围），与 HitFrames 一一对应。</summary>
    private static readonly float[] HitRadii = { 75f, 175f, 275f };

    private SEnums explodeEffect;

    public void BeginExplodeAttack(Character owner, int level, int dis, float DMG, Traits _traits, SubTraits _subtraits, AgainstCareer opponentCE, DamageRelatedEffect dre, List<CharacterEffect> enemyEffect, List<AttackType> atkTypes)
    {
        CharacterTargetManager.Instance.RegisterProjectile(this);
        SetAttackOwner(owner);
        // 夹成至少 1：duration 填 0 的话循环体一次都不执行，单位生成后立刻自毁，
        // 表现上等于「这个被动静默失效」，排查起来很费劲。填错至少还能炸一次。
        explode_level = Mathf.Max(1, level);
        distance = dis / 100f;
        realDamage = new int[1] { Mathf.Max(0, Mathf.RoundToInt(DMG)) };
        traits = _traits;
        subtraits = _subtraits;
        againstCareer = opponentCE;
        DRE = dre;
        //
        characterEffects = enemyEffect.Select(e => JsonUtility.FromJson<CharacterEffect>(JsonUtility.ToJson(e))).ToArray();
        foreach (var ef in characterEffects) ef.probability = 100;
        ATKTypes = new List<AttackType> { AttackType.explosion };
        for (int i = 0; i < atkTypes.Count; i++) ATKTypes.Add(atkTypes[i]);
        InitializeExplode();
    }

    public override float GetFactor() { return 1; }
    public override void InitializeCharacter() { StartCoroutine(SummonExplode()); }
    public override void SetAttackRange(float near, float far)
    {
        CharacterTargetManager.Instance.SetCharacterAttackRange(this, near, far);
    }
    public override void UpdateAnimation() { }
    private void InitializeExplode()
    {
        explodeEffect = IsCat() ? SEnums.explode : SEnums.explode_e;
    }
    private IEnumerator SummonExplode()
    {
        int sign = IsCat() ? -1 : 1;
        Vector3 basePos = transform.position;
        if (basePos.y < -900) basePos = basePos + new Vector3(0, 1000, 0);
        float explodeX = basePos.x + distance * sign;

        // 本体先挪到爆心：判定范围是以本体为中心算的（见 SetAttackRange + RefreshTargetsForProjectile）。
        transform.position = new Vector3(explodeX, basePos.y, basePos.z);

        // 音效由每次判定单独播（见 ApplyProjectileAttack），所以这里生成表现时不播，
        // 否则前摇一开始就会先响一声，和三次爆炸的节奏错开。
        AnimationDisplayer ade = EM != null
            ? EM.InstantiateBattleObject(explodeEffect, explodeX, basePos.y, false)
            : null;

        for (int i = 0; i < explode_level; i++)
        {
            // 前摇：第二次及以后的爆炸要把动画拨回 0，否则只有第一次有前摇。
            if (ade != null) ade.SetMaanimPointer(0);
            for (int j = 0; j < PrepFrames; j++) yield return new WaitForFixedUpdate();

            // 开了「不生成战斗特效」时 ade 为 null，只是没有美术，下面的判定节奏不变。
            if (ade != null) ade.SetMaanimPointer(1);
            for (int f = 0; f < AttackFrames; f++)
            {
                for (int h = 0; h < HitFrames.Length; h++)
                {
                    if (f != HitFrames[h]) continue;
                    SetAttackRange(-HitRadii[h], HitRadii[h]);
                    ApplyProjectileAttack(HitScales[h]);
                }
                yield return new WaitForFixedUpdate();
            }
        }

        if (ade != null) EM.RecycleBattleObject(ade, explodeEffect.ToString());
        Destroy(gameObject);
    }
    public override void ReceiveAttack(Character attacker, float DMG, Traits enemyTraits, SubTraits opponentSubtraits, AgainstCareer opponentAC, DamageRelatedEffect dre, List<CharacterEffect> enemyEffect, List<AttackType> atkTypes)
    {

    }

    private void ApplyProjectileAttack(float damageScale)
    {
        CharacterTargetManager.Instance.RefreshTargetsForProjectile(this);

        // 每次判定响一声，三次爆炸就是三声。
        EM?.PlayEffectSound(explodeEffect.ToString());

        float dmg = realDamage[0] * damageScale;

        for (int i = Targets.Count - 1; i >= 0; i--)
        {
            if (Targets[i] == null) continue;
            Character target = Targets[i].GetComponent<Character>();
            if (target == null) continue;
            if (target.GetHealth() <= 0) continue;
            target.ReceiveAttack(AttackSource, dmg, traits, subtraits, againstCareer, DRE, characterEffects.ToList(), ATKTypes);
            ReportProjectileKill(target);
        }
    }

    protected override void OnDestroy() => base.OnDestroy();
}
