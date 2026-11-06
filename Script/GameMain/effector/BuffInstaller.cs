using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class EffectInstaller : MonoBehaviour
{
    private const int BlockedEffectLifetime = 30;
    private const int InvalidEffectLifetime = 30;
    private const int HealEffectLifetime = 60;
    private const int StrengthenEffectLifetime = int.MaxValue;
    private const int SurviveEffectLifetime = 30;

    public static void Inflict(GameObject target, object effectName, float duration, float intensity)
    {
        int _duration = Mathf.FloorToInt(duration);
        int _intensity = Mathf.FloorToInt(intensity);
        Character character = target != null ? target.GetComponent<Character>() : null;
        // 击退的 duration 是「力量比例」而不是帧数（1 = DX 240，负数反向），抗性应当按比率
        // 线性削弱它。所以它必须在下面的取整门槛之前处理：FloorToInt 会把 0~1 之间的值
        // 截成 0，让 1 级击退碰上任何非零抗性都变成完全免疫。
        if (effectName is EffectName ename && ename == EffectName.knockback)
        {
            if (character == null || Mathf.Approximately(duration, 0f))
            {
                SpawnAttachedEffect(character, "effect_blocked", BlockedEffectLifetime);
                return;
            }
            character.StartKBCoroutine(KB_Type.knockBack, 240 * duration);
            return;
        }
        if (_duration == 0)
        {
            SpawnAttachedEffect(character, "effect_blocked", BlockedEffectLifetime);
            return;
        }
        switch (effectName)
        {
            case EffectName.weaken:
                Weaken wkn;
                if (target.GetComponent<Weaken>() != null) wkn = target.GetComponent<Weaken>();
                else wkn = target.AddComponent<Weaken>();
                KeepLongerDuration(wkn, _duration);
                wkn.SetIntensity(_intensity);
                break;
            case EffectName.stop:
                Stop stp;
                if (target.GetComponent<Stop>() != null) stp = target.GetComponent<Stop>();
                else stp = target.AddComponent<Stop>();
                KeepLongerDuration(stp, _duration);
                break;
            case EffectName.slow:
                Slow slw;
                if (target.GetComponent<Slow>() != null) slw = target.GetComponent<Slow>();
                else slw = target.AddComponent<Slow>();
                KeepLongerDuration(slw, _duration);
                break;
            case EffectName.toxic:
                Toxic txc;
                if (target.GetComponent<Toxic>() != null) txc = target.GetComponent<Toxic>();
                else txc = target.AddComponent<Toxic>();
                KeepLongerDuration(txc, _duration);
                // 复用已有组件时 Start/EffectInitializer 不会再跑，所以毒伤必须在这里显式结算，
                // 否则对已中毒的目标只是刷新了 duration，一滴血都不掉。
                txc.EffectOperation();
                break;
            case EffectName.wrap:
                Wrap wrp;
                if (target.GetComponent<Wrap>() != null) wrp = target.GetComponent<Wrap>();
                else wrp = target.AddComponent<Wrap>();
                KeepLongerDuration(wrp, _duration);
                wrp.intensity = _intensity;
                break;
            case EffectName.curse:
                Curse crs;
                if (target.GetComponent<Curse>() != null) crs = target.GetComponent<Curse>();
                else crs = target.AddComponent<Curse>();
                KeepLongerDuration(crs, _duration);
                break;
            case EffectName.dodge:
                // 有意为之：授予型闪避（Dodge 组件）必须知道「按谁的针对属性闪避」，
                // 而 Inflict 的签名里没有 Traits，所以走不通这条路。
                // 光环统一调 Dodge.Grant(target, auraTraits, ...)。这里显式列出只为了防止
                // 策划在 characterEffects 里挂上 dodge 后找不到为什么没反应。
                break;
            case EffectName.lacerate:
                Lacerate lac;
                if (target.GetComponent<Lacerate>() != null) lac = target.GetComponent<Lacerate>();
                else lac = target.AddComponent<Lacerate>();
                KeepLongerDuration(lac, _duration);
                break;
            case EffectName.deathmark:
                DeathMark dmk;
                if (target.GetComponent<DeathMark>() != null) dmk = target.GetComponent<DeathMark>();
                else dmk = target.AddComponent<DeathMark>();
                KeepLongerDuration(dmk, _duration);
                dmk.intensity = _intensity;
                break;
            //
            case AttackType.invalid:
                SpawnAttachedEffect(character, "invalid", InvalidEffectLifetime);
                break;
            case AttackType.heal:
                string healEffect = character != null && character.IsCat() ? "heal" : "heal_e";
                SpawnAttachedEffect(character, healEffect, HealEffectLifetime);
                break;
            case AbilityName.strengthen:
                string strengthenEffect = character != null && character.IsCat() ? "strengthen" : "strengthen_e";
                SpawnAttachedEffect(character, strengthenEffect, StrengthenEffectLifetime);
                break;
            case AbilityName.survive:
                SpawnAttachedEffect(character, "survive", SurviveEffectLifetime);
                break;
            default: break;
        }
    }

    /// <summary>
    /// 覆盖时留下更长的剩余帧数。新组件的 duration 还是 0，所以第一次挂上仍是这次的时长。
    /// </summary>
    private static void KeepLongerDuration(E effect, int incoming)
    {
        if (incoming > effect.duration) effect.duration = incoming;
    }

    private static void SpawnAttachedEffect(Character character, string effectName, int lifetimeFrames)
    {
        if (character == null || character.EM == null) return;
        character.EM.InstantiateAttachedBattleObject(
            effectName,
            character.transform.position,
            character.transform,
            worldPositionStays: true,
            playSound: true,
            lifetimeFrames: lifetimeFrames,
            // 效果标记，开了「不生成战斗特效」也要留着，否则看不出谁被挡刀/治疗/强化。
            essential: true);
    }
    //public void DisplayEffect(GameObject target, string effname)
    //{

    //}
}
