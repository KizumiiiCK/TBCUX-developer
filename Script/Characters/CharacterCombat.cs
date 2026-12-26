using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Unity.VisualScripting;
using UnityEngine;

public abstract partial class Character
{
    private const float CharacterTargetVolumeLength = 200;
    private const float KBDistanceCompensation = 1f;
    // 全抗性命中特效类型，只读共享，避免每次完全抵抗命中时分配新List
    protected static readonly List<AttackType> WaveInvalidHitTypes = new List<AttackType> { AttackType.wave_invalid };
    // 当本次攻击禁止触发效果时，职业克制也应失效（全false）。
    private static readonly AgainstCareer EmptyAgainstCareer = new AgainstCareer();
    // 被诅咒时对外输出的 DRE 按全 false 算，见 EffectiveDre。
    private static readonly DamageRelatedEffect EmptyDre = new DamageRelatedEffect();
    private bool incomingTraitCorresponding;
    protected string compareTagName = "";
    [SerializeField] public List<GameObject> Targets = new List<GameObject>();
    [SerializeField] public GameObject BaseTarget;
    private readonly List<Character> lastAttackHitTargets = new List<Character>(8);
    private KB_Type lastTriggeredKBType = KB_Type.none;
    private int attackResolvedStep = -1;
    private bool attackResolvedThisStep;

    /* ====== ����ս���ӿ� ====== */
    public void SetSearchTagName(string name) { compareTagName = name; }
    public bool IsCat() => gameObject.CompareTag("Cat");

    /* ====== �ڲ�ʵ�� ====== */
    private T GetTarget<T>(GameObject go) where T : Character
    {
        if (go == null) return null;
        return go.CompareTag("Cat") ? go.GetComponent<CatCharacter>() as T
                                     : go.GetComponent<EnemyCharacter>() as T;
    }

    /// <summary>
    /// 按各效果自身的 probability（乘 GetFactor）掷一次骰，返回本次攻击真正要附加的效果。
    /// public 是给不走 Attack() 的被动用的（如 DeadSoul 在死亡时补一发 Surge），
    /// 这样脱离普攻流程产生的攻击也和普攻用同一套附带效果规则。
    /// </summary>
    public List<CharacterEffect> DetermineSelfATKEffects()
    {
        var list = new List<CharacterEffect>();
        float sf = GetFactor();
        foreach (var ce in characterEffects)
        {
            if (Random.Range(0, 100) < ce.probability * sf)
                list.Add(ce);
        }
        return list;
    }
    private bool CanHitTargetNow(Character target)
    {
        if (target == null || target.gameObject == null || !target.gameObject.activeInHierarchy) return false;
        return !CharacterTargetManager.Instance.IsCharacterUndetectable(target) || CanTargetUndetectable();
    }

    #region Attack Functions
    protected void ResetAttackResolveState()
    {
        attackResolvedStep = -1;
        attackResolvedThisStep = false;
    }

    protected bool ShouldResolveAttackFrame(int attackFrame)
    {
        if (attackResolvedStep != animateStep)
        {
            attackResolvedStep = animateStep;
            attackResolvedThisStep = false;
        }
        if (attackResolvedThisStep) return false;
        if (animatedframes != attackFrame) return false;
        attackResolvedThisStep = true;
        return true;
    }

    public void Attack(float dmg, bool areaAttack, bool doNotTrigger, bool doNotTriggerAbilities, GameObject specific = null)
    {
        Character GetTarget<T>(GameObject go) where T : Character
        {
            if (go == null) return null;
            if (go.CompareTag("Cat"))
                return go.GetComponent<CatCharacter>() as T;
            else
                return go.GetComponent<EnemyCharacter>() as T;
        }
        lastAttackHitTargets.Clear();
        Targets.RemoveAll(go => go == null);
        GameObject baseTarget = GetValidBaseTarget();
        if (Targets.Count != 0 || baseTarget != null || specific != null)
        {
            List<CharacterEffect> decisionEff = new List<CharacterEffect>();
            List<AttackType> types = new List<AttackType>();
            AgainstCareer effectiveAgainstCareer = doNotTrigger ? EmptyAgainstCareer : EffectiveAgainstCareer;
            DamageRelatedEffect effectiveDre = EffectiveDre;
            foreach (var at in ATKTypes) types.Add(at);
            //float dmg = realDamage[animateStep] * ATK_muiltipier;
            dmg *= ATK_muiltipier;
            // 标了 DoNotTriggerAbilities 的段仍要跑分发：里面会跳过暴击/波动，
            // 只留下 Aux_SelfDamage 这种必须改写本击的限制。
            Passive_OnAttacking(ref dmg, ref types, doNotTriggerAbilities);
            if (!doNotTriggerAbilities)
            {
                // 被动（如 ProjectileLauncher）可能在这里 RemoveAllTarget() 来接管本次命中。
                // Targets 在下面是实时读的，基地目标却是上面缓存的局部变量，必须重新取一次，
                // 否则群攻分支会用失效的引用再打基地一次（弹幕伤害 + 原生伤害双击）。
                baseTarget = GetValidBaseTarget();
            }
            if (specific != null)
            {
                decisionEff = DetermineSelfATKEffects();
                Character Target = GetTarget<Character>(specific);
                if (CanHitTargetNow(Target))
                {
                    if (Target != null && Target.IsCat() == IsCat())
                        types.Add(AttackType.friendly);
                    Target?.ReceiveAttack(AttackSource, dmg, traits, subtraits, effectiveAgainstCareer, effectiveDre, decisionEff, types);
                    TryRecordHitTarget(Target);
                    if (ShouldRecordProficiency()) levelController.RecordProficency_DamageDealt(NameCode, (int)dmg);
                }
            }
            else
            {
                // characterEffects 仍在这里掷。诅咒不在这里挡：弹幕、波动会另拷一份列表，
                // 统一在 ApplyOnHitEffectsThenTakeDamage 里按攻击者的诅咒状态丢掉。
                if (!doNotTrigger)
                {
                    decisionEff = DetermineSelfATKEffects();
                }

                if (!areaAttack)
                {
                    Character Target = GetTarget<Character>(FindNearest());
                    if (CanHitTargetNow(Target))
                    {
                        if (Target != null && Target.IsCat() == IsCat())
                            types.Add(AttackType.friendly);
                        Target?.ReceiveAttack(AttackSource, dmg, traits, subtraits, effectiveAgainstCareer, effectiveDre, decisionEff, types);
                        TryRecordHitTarget(Target);
                        if (ShouldRecordProficiency()) levelController.RecordProficency_DamageDealt(NameCode, (int)dmg);
                    }
                }
                else
                {
                    int allTargetCount = Targets.Count + (baseTarget != null && !Targets.Contains(baseTarget) ? 1 : 0);
                    if (ShouldRecordProficiency()) levelController.RecordProficency_DamageDealt(NameCode, (int)dmg * allTargetCount);//simple count for area atk
                    for (int i = Targets.Count - 1; i >= 0; i--)
                    {
                        Character ec = GetTarget<Character>(Targets[i]);
                        if (!CanHitTargetNow(ec)) continue;
                        if (ec != null && ec.IsCat() == IsCat())
                            types.Add(AttackType.friendly);
                        ec?.ReceiveAttack(AttackSource, dmg, traits, subtraits, effectiveAgainstCareer, effectiveDre, decisionEff, types);
                        TryRecordHitTarget(ec);
                    }
                    if (baseTarget != null && !Targets.Contains(baseTarget))
                    {
                        Character bt = GetTarget<Character>(baseTarget);
                        if (CanHitTargetNow(bt))
                        {
                            if (bt != null && bt.IsCat() == IsCat())
                                types.Add(AttackType.friendly);
                            bt?.ReceiveAttack(AttackSource, dmg, traits, subtraits, effectiveAgainstCareer, effectiveDre, decisionEff, types);
                            TryRecordHitTarget(bt);
                        }
                    }
                }
                if (!doNotTriggerAbilities)
                {
                    Passive_OnAfterAttack(dmg, decisionEff, types);
                }
            }
        }

        animateStep++;
        if (animateStep == realDamage.Length)
        {
            FinishAttack();
        }
        else
        {
            if (atkInfos[animateStep].Friendly) Supporter_Target_Switch();
            else Supporter_Target_Switch(true);
            SetAttackRange(atkInfos[animateStep].ATKRange.x, atkInfos[animateStep].ATKRange.y);
        }
    }
    protected void FinishAttack()
    {
        realReload = 0; 
        animateStep = 0;
        Supporter_Target_Switch(true); // 重置Friendly模式
        ResetAttackRangeToDetection();
        for(int i = Targets.Count - 1; i >= 0; i--)
        {
            if (Targets[i]==null) Targets.RemoveAt(i);
        }
    }
    public void ExitAttack()
    {
        onATK = false;
        ResetAttackResolveState();
        animateStep = 0;
        animatedframes = 0;
        SwitchAnimation(0);
        Passive_OnExitAttack();
    }

    public void AbortCurrentAttackForControl()
    {
        if (!onATK) return;
        onATK = false;
        ResetAttackResolveState();
        animateStep = 0;
        animatedframes = 0;
        realReload = 0;
        Supporter_Target_Switch(true);
        ResetAttackRangeToDetection();
    }
    protected bool AreCorrespondingTraits(Traits targetTrait, List<AttackType> atkTypes = null)
    {
        if (atkTypes != null && atkTypes.Contains(AttackType.friendly)) return true;
        if (targetTrait == null) return false;
        return (targetTrait.Red && traits.Red) ||
               (targetTrait.Flt && traits.Flt) ||
               (targetTrait.Blk && traits.Blk) ||
               (targetTrait.Mtl && traits.Mtl) ||
               (targetTrait.Ang && traits.Ang) ||
               (targetTrait.Aln && traits.Aln) ||
               (targetTrait.Z && traits.Z) ||
               (targetTrait.Re && traits.Re) ||
               (targetTrait.Aku && traits.Aku) ||
               (targetTrait.None && traits.None);
    }
    protected void SetIncomingTraitCorresponding(bool matched) => incomingTraitCorresponding = matched;
    public bool HasIncomingTraitCorresponding() => incomingTraitCorresponding;
    public void RemoveAllTarget() { Targets = new List<GameObject>(); BaseTarget = null; }
    public void SetAttackStartMinTargets(int minTargets)
    {
        attackStartMinTargets = minTargets < 0 ? int.MaxValue : Mathf.Max(1, minTargets);
    }
    protected bool HasAttackStancePresence()
    {
        if (GetValidBaseTarget() != null) return true;
        int count = Targets != null ? Targets.Count : 0;
        return count >= attackStartMinTargets;
    }
    /// <summary>对外暴露「当前是否已经站在可攻击位」。被动里的移动行为（追击）靠它判停。</summary>
    public bool IsInAttackStance() => HasAttackStancePresence();
    public GameObject FindNearest()
    {
        GameObject baseTarget = GetValidBaseTarget();
        GameObject target = null;
        foreach (var go in Targets)
        {
            if (go == null) continue;
            if (target == null)
            {
                target = go;
                continue;
            }
            if (target.transform.position.x < go.transform.position.x == IsCat()) target = go;
        }
        if (target == null) return baseTarget;
        if (baseTarget != null && (target.transform.position.x < baseTarget.transform.position.x == IsCat()))
            return baseTarget;
        return target;
    }//Find the min-distance inside the targets list
    public void SetATKmuiltipier(float ratio) { ATK_muiltipier = ratio; }
    public void SetMAXmuiltipier(float ratio) { MAX_muiltipier += ratio-1; }
    public void SetMuiltipierToMAX() { ATK_muiltipier = MAX_muiltipier; }

    public void Supporter_Target_Switch(bool switchback = false)
    {
        // 切换Friendly攻击模式（攻击同阵营）
        // switchback=false: 切换到Friendly模式（攻击同阵营）
        // switchback=true: 切换回正常模式（攻击敌对阵营）
        //
        // 这里只写模式，不清空 Targets。CharacterTargetManager 每轮 tick 都是覆盖式重算，
        // 清空既不会触发重算，又会在下一轮 tick 前留下一段空目标窗口——那段窗口里 Attack()
        // 会被 Targets 为空的入口判定挡掉，整段攻击静默作废（AttackBox 时代靠清空来强制
        // 重新检测，那套前提已经不存在了）。真正的同步点是随后的 SetAttackRange。
        CharacterTargetManager.Instance.SetCharacterFriendlyMode(this, !switchback);
    }
    #endregion

    #region Under Attack Functions
    protected void TakeEffects(List<CharacterEffect> enemyEffect, bool sageBuff = false, List<AttackType> atkTypes = null, bool skipDisplacement = false)
    {
        if (enemyEffect == null) return;
        bool friendlyAttack = atkTypes != null && atkTypes.Contains(AttackType.friendly);
        float sagemultiplier = (subtraits.Sage && !sageBuff) ? 0.3f : 1;
        foreach (var ee in enemyEffect)
        {
            if (skipDisplacement && (ee.name == EffectName.knockback || ee.name == EffectName.wrap))
                continue;
            int resisted = 0;
            foreach (var myer in effectResistances)
                {
                    if (ee.name == myer.name)
                    {
                        resisted = myer.probability;
                        break;
                    }
                }
            float real_duration = ee.duration * sagemultiplier * CounterT(resisted);
            EffectInstaller.Inflict(gameObject, ee.name, real_duration, ee.intensity);
        }
    }

    /// <summary>
    /// 与 TakeDMG 同一条硬度判定。最终伤害算完后、挂效果前调用：
    /// 会打出 KB_Type.none 时丢掉克制击退，并跳过本击自带的 knockback / wrap。
    /// </summary>
    protected bool WouldTriggerHardnessKB(float dmg)
    {
        if (dmg == 0f || dmg < -1f) return false;
        float afterhealth = realHealth - dmg;
        return afterhealth <= 0f || afterhealth < maxHealth - (realKBtimes + 1) * hardness;
    }

    protected void ApplyOnHitEffectsThenTakeDamage(float DMG, List<CharacterEffect> enemyEffect, bool sageBuff, List<AttackType> atkTypes, bool applyAttackEffects, Character attacker)
    {
        bool hardnessKB = WouldTriggerHardnessKB(DMG);
        if (hardnessKB) careerCounter?.DiscardPendingKnockback();
        else careerCounter?.FlushPendingKnockback(this);
        // 攻击者被诅咒时不挂它的 characterEffects。能力不进这份列表，所以照常生效。
        // 用 AttackSource：波动、冲击、弹幕报的是发起者，诅咒期间它们带出去的效果一并丢掉。
        if (applyAttackEffects && (attacker == null || !attacker.IsCursed()))
            TakeEffects(enemyEffect, sageBuff, atkTypes, skipDisplacement: hardnessKB);
        TakeDMG(DMG);
    }
    /// <param name="attacker">
    /// 这一击的来源单位。<b>可能为 null</b>：毒伤、亡语分摊、跳关伤害这类拿不到来源的伤害就是 null，
    /// 所有消费方必须按「没有攻击者」处理，不能假设非空。自伤（裂伤反噬、献祭）传自己，
    /// 所以消费方还要能接受 attacker == this。
    /// <para>
    /// 传进来的是发起者的 <see cref="AttackSource"/>，即波动/冲击/弹幕/基地炮会报告它们背后的
    /// 那只单位，而不是自己——否则同一只猫的每一发都会被当成一个独立的攻击者。
    /// </para>
    /// 生命周期：攻击者可能在同一帧死亡或销毁，所以只能当帧使用。需要跨帧留存时存
    /// instanceID + 帧号，不要留裸引用。
    /// </param>
    public abstract void ReceiveAttack(Character attacker, float DMG, Traits enemyTraits, SubTraits opponentSubtraits, AgainstCareer opponentCE, DamageRelatedEffect dre, List<CharacterEffect> enemyEffect, List<AttackType> atkTypes);
    private CareerCounter careerCounter;
    /// <summary>
    /// 职业克制。机制与全部数值在 <see cref="CareerCounterConfig"/>，这里只负责「有没有构成克制」
    /// 和状态机的懒创建——没被克制过的单位不会分配任何东西。
    /// </summary>
    protected void DMG_CarrerEffects(Character attacker, ref float DMG, AgainstCareer opponentAC)
    {
        int matchMask = CareerCounter.MatchMask(career, opponentAC);
        if (matchMask == 0) return;
        if (careerCounter == null) careerCounter = new CareerCounter();
        careerCounter.Apply(this, attacker, matchMask, ref DMG);
    }
    protected void TakeDMG(float DMG)
    {
        float afterhealth = realHealth - DMG;
        if (DMG < -1) EM.InstantiateBattleObject(IsCat() ? SEnums.heal : SEnums.heal_e, transform.position.x, transform.position.y);
        else if (DMG == 0) EM.InstantiateBattleObject(SEnums.invalid, transform.position.x, transform.position.y);
        else if (afterhealth <= 0f || afterhealth < maxHealth - (realKBtimes + 1) * hardness)
        {
            realKBtimes = (int)((maxHealth - afterhealth) / hardness);
            if (coroutineKB == null)
            {
                lastTriggeredKBType = KB_Type.none;
                coroutineKB = StartCoroutine(PerformKB());
            }
        }
        realHealth = afterhealth;
        if (realHealth > maxHealth) realHealth = maxHealth;
        if (DMG > 0f && maxHealth > 0f)
        {
            float damageRatio = Mathf.Clamp01(DMG / maxHealth);
            CharacterTargetManager.Instance.NotifyCharacterDamaged(this, damageRatio);
        }
        if (ShouldRecordProficiency()) levelController.RecordProficency_DamageTaken(NameCode, (int)Mathf.Max(DMG,0));
    }
    protected float CounterT(int duration) { return (100 - duration) / 100f; }
    public virtual void StartKBCoroutine(KB_Type kbt = KB_Type.none, float DX = 400)
    {
        if (Speed == 0 && GetHealth() > 1) return;
        externalAnimControl = false;
        if (coroutineKB == null)
        {
            lastTriggeredKBType = kbt;
            coroutineKB = StartCoroutine(PerformKB(kbt, DX));
        }
    }
    protected IEnumerator PerformKB(KB_Type kbt = KB_Type.none, float DX = 400)
    {
        int duration = 24;
        float speedY = 9;
        switch (kbt)
        {
            case KB_Type.none: duration = 24; DX = 400; speedY = 9; break;
            case KB_Type.knockBack: duration = 15; speedY = 0; break;
            case KB_Type.pushBack: duration = 12; DX = 60; speedY = 4; break;
            case KB_Type.bossShock: duration = 45; DX = 700; speedY = 9; break;
            default: break;
        }
        int d1 = duration * 2 / 3;
        int d2 = duration - d1;
        externalAnimControl = false;
        onKB = true; onATK = false;
        // KB can interrupt a Friendly attack step; force search mode back to enemy side.
        CharacterTargetManager.Instance.SetCharacterFriendlyMode(this, false);
        CharacterTargetManager.Instance.NotifyCharacterStatePulse(this, EmotionBattleState.kb);
        ResetAttackRangeToDetection();
        SwitchAnimation(3);
        Targets.Clear();
        BaseTarget = null;

        Passive_OnBeforeKB();

        int sign = gameObject.CompareTag("Cat") ? 1 : -1;
        float targetX = transform.position.x + sign * (DX * KBDistanceCompensation / 100f);
        float lerptime = 1 / (float)duration;
        for (int i = 0; i < duration; i++)
        {
            float deltaY = i <= d1
                ? (speedY - (speedY * i / (d1 / 2))) * Time.deltaTime
                : (speedY - (speedY * (i - d1) / (d2 / 2))) * Time.deltaTime;
            float lerpX = Mathf.Lerp(transform.position.x, targetX, lerptime);
            transform.position = new Vector2(lerpX, transform.position.y + deltaY);
            if (i <= d1) SwitchAnimation(3);
            if (i == duration - 1)
            {
                if (realHealth <= 0)
                {
                    Passive_OnDead();
                    if (SkipDestroyCombatAccounting)
                    {
                        onKB = false;
                        coroutineKB = null;
                        yield break;
                    }
                    if (realHealth <= 0) Dead();
                }// check death
                transform.position = new Vector2(transform.position.x, startingY);
                Targets.Clear();
                BaseTarget = null;
                SwitchAnimation(0);
                onKB = false;
                coroutineKB = null;
                //GetStrategy();
            }
            yield return new WaitForFixedUpdate();//Operate per frame
        }
        Passive_OnAfterKB();
    }//Play KB animation, with disable everything else
    protected void HitEffect(List<AttackType> types)
    {
        //Under attacked
        //EM.InstantiateEffect(SEnums.bite, transform.position.x);
        EM.InstantiateBattleObject(SEnums.bite, transform.position.x, transform.position.y);
        // 自伤、治愈转伤害（Aux_SelfDamage / Aux_HealDamage / Sacrifice）传的是 null。
        if (types == null) return;
        foreach (var t in types)
        {
            switch (t)
            {
                //case AttackType.baseCannon: EM.InstantiateBattleObject(SEnums.bite, transform.position.x, transform.position.y); break;
                //case AttackType.none: EM.InstantiateBattleObject(SEnums.bite, transform.position.x, transform.position.y); break;
                //case AttackType.wave: EM.InstantiateBattleObject(SEnums.bite, transform.position.x, transform.position.y); break;
                //case AttackType.surge: EM.InstantiateBattleObject(SEnums.bite, transform.position.x, transform.position.y); break;
                case AttackType.wave_invalid: EM.InstantiateBattleObject(SEnums.wave_invalid, transform.position.x, transform.position.y); break;
                case AttackType.invalid: EM.InstantiateBattleObject(SEnums.invalid, transform.position.x, transform.position.y); break;
                case AttackType.critical: EM.InstantiateBattleObject(SEnums.critical, transform.position.x, transform.position.y); break;
                case AttackType.savage: EM.InstantiateBattleObject(SEnums.savage, transform.position.x, transform.position.y); break;
                case AttackType.zombieKiller: break;
                default: break;
            }
        }
    }
    public virtual void SetAttackRange(float near, float far) { }
    /// <summary>
    /// 把攻击范围复位成出场时的检测范围。攻击结束、被击退、被外部动画（AnimationDrivingPassive）
    /// 接管结束后都该回到这个状态，否则单位会一直带着某个攻击段的窄范围。
    /// detectionScale 用于按比例缩放远端（如策略「防守」只用一半检测范围），
    /// 近端始终是 -CharacterTargetVolumeLength，避免各处手写 0 造成近身范围不一致。
    /// </summary>
    public void ResetAttackRangeToDetection(float detectionScale = 1f) => SetAttackRange(-CharacterTargetVolumeLength, DetectionRange * detectionScale);
    public virtual void DMG_DREeffects(ref float DMG, DamageRelatedEffect dre) { }
    public virtual void DMG_SubTraitsEffects(ref float DMG, SubTraits opponentSubtraits) { }
    public void Wave_Attack(int level, bool mini, float DMG, List<CharacterEffect> enemyEffect, List<AttackType> atkTypes)
    {
        GameObject wuPrefab = BundledAddressables.LoadSync<GameObject>(
            IsCat() ? "Units/Cat Units/waveunit" : "Units/Enemy Units/waveunit");
        if (wuPrefab == null) return;
        WaveUnit ww = Instantiate(wuPrefab, transform.position, Quaternion.identity).GetComponent<WaveUnit>();
        CharacterTargetManager.Instance.RegisterProjectile(ww);
        ww.BeginWaveAttack(this, level, mini, DMG, traits, subtraits, EffectiveAgainstCareer, EffectiveDre, enemyEffect, atkTypes);
    }
    /// <summary>
    /// 在身前 dis（1/100 世界单位）处放一发 Surge。
    /// delayFrames 让 surgeunit 生成后先空转若干帧再出现并判定，
    /// 给「死亡后 30 帧才放亡魂」这类有前摇的来源用——等待由 surgeunit 自己数，
    /// 所以发起者当场消失也不影响。
    /// </summary>
    public void Surge_Attack(int level, bool mini, int dis, float DMG, List<CharacterEffect> enemyEffect, List<AttackType> atkTypes, int delayFrames = 0)
    {
        GameObject suPrefab = BundledAddressables.LoadSync<GameObject>(
            IsCat() ? "Units/Cat Units/surgeunit" : "Units/Enemy Units/surgeunit");
        if (suPrefab == null) return;
        SurgeUnit ss = Instantiate(suPrefab, transform.position, Quaternion.identity).GetComponent<SurgeUnit>();
        CharacterTargetManager.Instance.RegisterProjectile(ss);
        ss.BeginSurgeAttack(this, level, mini, dis, DMG, traits, subtraits, EffectiveAgainstCareer, EffectiveDre, enemyEffect, atkTypes, delayFrames);
    }
    /// <summary>
    /// 在身前 dis（1/100 世界单位，跟 surge 一致）处放一发爆炸波。
    /// level 是爆炸次数；每次爆炸内部还有三段向外扩张的判定，详见 ExplodeUnit。
    /// <para>
    /// oppositeFaction：生成<b>对方阵营</b>的爆波。阵营完全由预制体 Tag 经 IsCat() 决定
    /// （RegisterProjectile 和 RefreshTargetsForProjectile 都只看这个），所以这里只需要换个预制体。
    /// 死亡标记用它：猫死了炸猫、敌死了炸敌。
    /// </para>
    /// <para>
    /// pureDamage：不带属性/特性/职业克制/附带 debuff 的纯伤害爆波。
    /// traits 为 null 时 AreCorrespondingTraits 返回 false，于是：
    /// 伤害照落（TakeDMG 在 ApplyOnHitEffectsThenTakeDamage 里是无条件的），
    /// 但不吃超伤/抗伤、不触发针对属性被动、不附带任何 debuff。
    /// 「硬度转化为爆炸伤害」正好要这种不受属性克制体系干扰的固定伤害。
    /// owner 也不传：ReceiveAttack 的 attacker 文档明确写了只能当帧使用，
    /// 而死者在 Dead() 里立即 Destroy，爆波却要活 40+ 帧。
    /// </para>
    /// </summary>
    public void Explode_Attack(int level, int dis, float DMG, List<CharacterEffect> enemyEffect, List<AttackType> atkTypes, bool oppositeFaction = false, bool pureDamage = false)
    {
        bool spawnAsCat = oppositeFaction ? !IsCat() : IsCat();
        GameObject euPrefab = BundledAddressables.LoadSync<GameObject>(
            spawnAsCat ? "Units/Cat Units/explodeunit" : "Units/Enemy Units/explodeunit");
        if (euPrefab == null) return;
        ExplodeUnit ee = Instantiate(euPrefab, transform.position, Quaternion.identity).GetComponent<ExplodeUnit>();
        CharacterTargetManager.Instance.RegisterProjectile(ee);
        if (pureDamage)
        {
            ee.BeginExplodeAttack(null, level, dis, DMG, null, null, null, null, new List<CharacterEffect>(), new List<AttackType>());
            return;
        }
        ee.BeginExplodeAttack(this, level, dis, DMG, traits, subtraits, EffectiveAgainstCareer, EffectiveDre, enemyEffect, atkTypes);
    }
    /// <summary>
    /// 这个单位一整套攻击的总强度：atkInfos 各段攻击力的<b>绝对值</b>之和，乘战斗数值倍率，再乘攻击力增益。
    /// <para>
    /// 取绝对值是因为治疗段的 ATK 存的是负数（Friendly=1 的那一段，如 -128）。按原值相加的话，
    /// 纯奶妈会得到一个负的总和、混合单位的治疗量会把伤害抵掉一部分——但「治疗 128」同样是
    /// 128 点攻击强度，不该因为符号就当它没有。所以这里按量级求和。
    /// </para>
    /// GetCombatStatMultiplier 就是猫咪等级/宝物/Power、敌人关卡强化的那个统一倍率，
    /// realDamage 各段也是这么算出来的；这里不直接求和 realDamage 是因为它是 int[]，
    /// 猫咪那条路（LoadCharacterData 乘宝物取整、InitializeCharacter 再乘等级取整）会截断两次。
    /// ATK_muiltipier 是 ATK_Buffer 之类的临时增益，普攻在 Attack() 里也乘它，跟着乘才对得上实战。
    /// </summary>
    public float GetTotalAttackDamage()
    {
        if (atkInfos == null) return 0f;
        float sum = 0f;
        for (int i = 0; i < atkInfos.Length; i++)
        {
            if (atkInfos[i] == null) continue;
            sum += Mathf.Abs(atkInfos[i].ATK);
        }
        return sum * GetCombatStatMultiplier() * ATK_muiltipier;
    }
    public virtual void Dead()
    {
        // 所有死法的唯一汇点：销毁前给被动最后一次通知。
        // 注意和 Passive_OnDead 的区别：后者只在 KB 死亡路径里发、且可被复活/变身推翻。
        Passive_OnFinalDead();
        EM.InstantiateBattleObject(SEnums.soul, transform.position.x, transform.position.y);
        Destroy(gameObject);
        if (coroutineKB != null) StopCoroutine(coroutineKB);
    }
    protected void BaseResist()
    {
        var list = atkTypeResis?.ToList() ?? new List<AttackTypeResistance>();
        list.Add(new AttackTypeResistance { type = AttackType.baseCannon, intensity = 100 });
        list.Add(new AttackTypeResistance { type = AttackType.wave, intensity = 100 });
        list.Add(new AttackTypeResistance { type = AttackType.surge, intensity = 100 });
        list.Add(new AttackTypeResistance { type = AttackType.explosion, intensity = 100 });
        atkTypeResis = list.ToArray();
    }
    #endregion

    #region External Modifiers
    public void SetPower(float pw) => Power = pw;
    public void SetSkillFactor(float sf) => skillfactor = sf;
    public float TBCspeedTranslator(int spd) => spd / 10f;
    public void ChangeSpeed(int spd) => realSpeed = spd;
    public void SetCurseStatus(bool curse) => onCurse = curse;
    public bool IsCursed() => onCurse;
    /// <summary>
    /// 外部授予的闪避（<see cref="Dodge"/> 组件）的缓存引用，让 ReceiveAttack 热路径不用
    /// 每次 GetComponent。组件被销毁时自己来 Clear，和 onCurse 一个套路。
    /// </summary>
    private Dodge grantedDodge;
    public void SetDodgeEffect(Dodge dodge) => grantedDodge = dodge;
    public void ClearDodgeEffect(Dodge dodge) { if (grantedDodge == dodge) grantedDodge = null; }
    /// <summary>
    /// 授予型闪避的统一入口。必须在 ReceiveAttack 里调（那里才有 enemyTraits），
    /// 并且只对正伤害生效：负数 DMG 是治疗，绝不能被闪掉。
    /// </summary>
    protected bool TryGrantedDodge(float DMG, Traits enemyTraits, List<AttackType> atkTypes)
    {
        if (DMG <= 0f) return false;
        if (grantedDodge == null) return false;
        return grantedDodge.TryDodge(enemyTraits, atkTypes);
    }
    /// <summary>
    /// 诅咒封的是打出去的 DRE 和 againstCareer，挨打时自己的 tough/aegis 也不生效
    /// （见 CatCharacter.DMG_DREeffects）。characterEffects 在命中时丢掉
    /// （见 ApplyOnHitEffectsThenTakeDamage）。abilities 不受诅咒影响。
    /// <para>
    /// 不受诅咒影响的还有：SubTraits、attack type 抗性（atkTypeResis）、
    /// debuff 抗性（effectResistances）。衍生攻击要跟着用这两个属性，否则诅咒只对普攻生效。
    /// </para>
    /// </summary>
    public AgainstCareer EffectiveAgainstCareer => onCurse ? EmptyAgainstCareer : againstCareer;
    public DamageRelatedEffect EffectiveDre => onCurse ? EmptyDre : DRE;

    /// <summary>
    /// 这一击该算在谁头上。波动/冲击/弹幕这类「每次攻击新生成一个 Character」的衍生单位
    /// 要把发起者记在 <see cref="attackOwner"/> 上，否则同一只猫的每一发都会被受击方当成
    /// 一个独立的攻击者（按攻击者计数的机制会直接失真）。
    /// <para>
    /// 发起者先死的情况不用特殊处理：销毁后的引用 == null 成立，这里自动退回报告自身。
    /// </para>
    /// </summary>
    protected Character attackOwner;
    public Character AttackSource => attackOwner != null ? attackOwner : this;
    public void SetAttackOwner(Character owner) => attackOwner = owner != null && owner != this ? owner : null;
    public float GetHealth() => realHealth;
    public float GetMaxHealth()=>maxHealth;
    /// <summary>
    /// 硬度 = maxHealth / max(1, KB)，即「掉一格血条要吃多少伤」。
    /// 死亡标记的爆波伤害就是这个值。不要在调用方重算：
    /// 那会漏掉 Mathf.Max(1, KB) 那层防 0 除（KB 没填的数据不在少数）。
    /// </summary>
    public float GetHardness() => hardness;
    public void SetMaxHealth(float mh) => maxHealth = mh;
    public void SetHealth(int rh)=>realHealth = rh;
    public void ResetKBtimes()=>realKBtimes--;
    public void SyncKBStateToHealth()
    {
        if (hardness <= 0)
        {
            realKBtimes = 0;
            return;
        }
        int kbCount = (int)((maxHealth - realHealth) / hardness);
        int maxKbCount = Mathf.Max(0, KB - 1);
        realKBtimes = Mathf.Clamp(kbCount, 0, maxKbCount);
    }
    public int GetRealSpeed()=>realSpeed;
    public int GetAnimationStep()=>animateStep;
    public bool IsOnKB() => onKB;
    public KB_Type GetLastTriggeredKBType() => lastTriggeredKBType;
    public IReadOnlyList<Character> GetLastAttackHitTargets() => lastAttackHitTargets;
    public int GetReload() => Reload;
    public void SetReload(int reloadT) => Reload = reloadT < 0 ? 0 : reloadT;
    public int GetRealReload() => realReload;
    public void SetRealReload(int reloadT) => realReload = reloadT < 0 ? 0 : reloadT;

    /// <summary>身上是否还有 <see cref="E"/> 挂着的负面效果。槽位只有 5 个，多出来的效果仍要算上，所以直接查组件。</summary>
    public bool HasDebuff()
    {
        E[] effects = GetComponents<E>();
        for (int i = 0; i < effects.Length; i++)
        {
            if (effects[i] != null) return true;
        }
        return false;
    }

    /// <summary>
    /// 充能倍率层。战术档位这类「临时改攻速」的来源一律走这里，不要去写 <see cref="Reload"/> 本身：
    /// Reload 是绝对值，<c>Impatience</c> 每次攻击都在 <c>SetReload(GetReload() - duration)</c> 地累减它，
    /// 若再有人按基础值重算就会把那份累减抹掉，按当前值连乘又会指数衰减到 0。
    /// 倍率单独存一层之后，数据层（<c>BuffAtkFreq</c>）、运行时绝对值（<c>Impatience</c>）、
    /// 运行时倍率（战术）三者互不干扰。
    /// 形态变化后不重置：换形态时该角色仍处在同一个战术档位下。
    /// </summary>
    private float reloadScale = 1f;
    public float GetReloadScale() => reloadScale;
    public void SetReloadScale(float scale) => reloadScale = Mathf.Clamp(scale, 0.1f, 2f);

    /// <summary>
    /// 实际生效的充能帧数。所有「攒够充能了吗」的判定都必须用它，而不是裸 <see cref="Reload"/>。
    /// 倍率为 1 时逐位等于 Reload，不引入任何舍入漂移。
    /// </summary>
    public int EffectiveReload => reloadScale == 1f ? Reload : Mathf.Max(0, Mathf.RoundToInt(Reload * reloadScale));

    private void TryRecordHitTarget(Character target)
    {
        if (target == null) return;
        if (lastAttackHitTargets.Contains(target)) return;
        lastAttackHitTargets.Add(target);
    }

    /// <summary>
    /// 弹幕（波动/冲击/爆波）打死敌人后，把人头记给背后的发起者。
    /// <para>
    /// 这些弹幕自己调 target.ReceiveAttack，完全不经过发起者的 Attack()，
    /// 所以进不了 lastAttackHitTargets——ExtraMoney 那条被动看不到它们的击杀。
    /// 双倍金钱奖的是「谁抢到人头」，而波动是发起者打出去的，所以该算它的。
    /// </para>
    /// <para>
    /// 必须先查发起者身上有没有 ExtraMoney，否则所有波动的击杀都会变双倍。
    /// AttackSource == this 要排除：死亡标记的爆波刻意不传 owner，
    /// 那发爆炸不属于任何人的人头。
    /// 发起者可能已经死了（弹幕活得比它久），Unity 的伪 null 会让 source == null 成立，
    /// 这种情况下不给双倍——钱是给活着的那只猫的奖励。
    /// </para>
    /// </summary>
    protected void ReportProjectileKill(Character target)
    {
        if (target == null || target.GetHealth() > 0f) return;
        Character source = AttackSource;
        if (source == null || source == this) return;
        if (source.GetPassive<ExtraMoney>() == null) return;
        (target as EnemyCharacter)?.MarkDoubleKillMoney();
    }

    private GameObject GetValidBaseTarget()
    {
        if (BaseTarget == null) return null;
        if (!BaseTarget.activeInHierarchy) { BaseTarget = null; return null; }
        return BaseTarget;
    }
    #endregion


}
