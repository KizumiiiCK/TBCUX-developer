using System.Collections.Generic;
using UnityEngine;

public class EnemyCharacter : AnimatorCachedCharacter
{
    public float strengthenRate = 1;
    public override void InitializeCharacter()
    {
        maxHealth = Health * strengthenRate * Power;
        realHealth = maxHealth;
        // 同 CatCharacter：KB 可能来自预制体而没经过 LoadCharacterData 的归一。
        hardness = maxHealth / Mathf.Max(1, KB);
        realDamage = new int[atkInfos.Length];
        for (int i = 0; i < atkInfos.Length; i++)
        {
            realDamage[i] = (int)(atkInfos[i].ATK * strengthenRate *Power);
        }
        realSpeed = Speed;
        realKBtimes = 0;
        CacheTopPositionY();
        Debug.Log($"Enemy:{NameCode}, atk:{realDamage[0]}, hp:{maxHealth}");
    }
    public override void UpdateAnimation()
    {
        if (externalAnimControl) return;
        if (onATK)
        {
            animatedframes += frame_step;
            if (ShouldResolveAttackFrame(atkInfos[animateStep].frame))
            {
                Attack(
                    realDamage[animateStep],
                    areaATK,
                    atkInfos[animateStep].DoNotTriggerEffects,
                    doNotTriggerAbilities: atkInfos[animateStep].DoNotTriggerAbilities);
            }
            if (animatedframes == atkDuration)
            {
                ExitAttack();
            }
            return;
        }
        if (onKB) return;
        if (HasAttackStancePresence())
        {
            if (realReload >= EffectiveReload) {
                Passive_OnStartAttack();
                if (ConsumeAttackStartCancelRequest()) return;
                SwitchAnimation(2);
                onATK = true; 
                animateStep = 0;
                animatedframes = 0;
                ResetAttackResolveState();
                CharacterTargetManager.Instance.NotifyCharacterStatePulse(this, EmotionBattleState.attack);
                if (atkInfos[0].Friendly) Supporter_Target_Switch();
                SetAttackRange(atkInfos[0].ATKRange.x, atkInfos[0].ATKRange.y); 
            }
            else SwitchAnimation(1);
        }
        else 
        {
            SwitchAnimation(0);
            transform.Translate(new Vector2(TBCspeedTranslator(realSpeed) * Time.deltaTime, 0));
        }
    }//Rectify the cat's movement and animation

    public override float GetFactor()
    {
        return 1;
    }

    public override void DMG_DREeffects(ref float DMG, DamageRelatedEffect dre) 
    {
        if (dre == null) return;
        if (dre.massiveDamage) DMG = DMG * 4;
        if (dre.insaneDamage) DMG = DMG * 6;
        if (dre.strongAgainst) DMG = DMG * 1.5f;
    }
    public override void DMG_SubTraitsEffects(ref float DMG, SubTraits opponentSubtraits) 
    {
        if (opponentSubtraits == null) return;
        if (subtraits.Starred && opponentSubtraits.Starred) DMG *= 1.2f;
        if (subtraits.Colossus && opponentSubtraits.Colossus) DMG *= 1.6f;
        if (subtraits.Behemoth && opponentSubtraits.Behemoth) DMG *= 2.5f;
    }
    //public override void GetStrategy() { SetAttackRange(0,DetectionRange); }
    public override void SetAttackRange(float near,float far)
    {
        // 更新统一管理器中的攻击范围
        CharacterTargetManager.Instance.SetCharacterAttackRange(this, near, far);
    }
    private float killMoneyMultiplier = 1f;
    public void MarkDoubleKillMoney() => killMoneyMultiplier = 2f;

    protected override void OnDestroy()
    {
        base.OnDestroy();
        if (SkipDestroyCombatAccounting) return;
        if (levelController == null) { Debug.LogError("LC not found."); return; }
        levelController.AddMoney(Cost * LevelRestrictionHelper.GetKillMoneyMultiplier(levelController.LevelRestrictions) * killMoneyMultiplier);
        levelController.RemoveAnEnemy();
    }
    public override void ReceiveAttack(Character attacker, float DMG, Traits enemyTraits, SubTraits opponentSubtraits, AgainstCareer opponentAC, DamageRelatedEffect dre, List<CharacterEffect> enemyEffect, List<AttackType> atkTypes)
    {
        if(onKB) return;
        bool matchedTraits = AreCorrespondingTraits(enemyTraits, atkTypes);
        SetIncomingTraitCorresponding(matchedTraits);
        if (matchedTraits) Passive_OnMatchedTraits(atkTypes);
        if (atkTypes != null) foreach (var ar in atkTypeResis)
        {
            foreach (var at in atkTypes)
            {
                if (ar.type == at)
                {
                    if (ar.intensity > 99) { HitEffect(WaveInvalidHitTypes); return; }
                    else { DMG *= (100 - ar.intensity) / 100f; }
                }
            }
        }
        if (matchedTraits) DMG_DREeffects(ref DMG, dre);
        DMG_SubTraitsEffects(ref DMG, opponentSubtraits);
        DMG_CarrerEffects(attacker, ref DMG, opponentAC);
        // 授予型闪避（光环），理由见 CatCharacter.ReceiveAttack。
        if (TryGrantedDodge(DMG, enemyTraits, atkTypes)) DMG = 0f;
        Passive_OnBeforeTakeDamage(ref DMG, atkTypes);
        // 效果先挂、伤害后落，理由见 CatCharacter.ReceiveAttack。
        ApplyOnHitEffectsThenTakeDamage(DMG, enemyEffect, subtraits.Sage, atkTypes, matchedTraits && DMG > 0, attacker);
        HitEffect(atkTypes);
        Passive_OnAfterTakeDamage(attacker);
    }
}
