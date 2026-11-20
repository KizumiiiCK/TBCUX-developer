using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Xml.Linq;
using UnityEngine;

public class SurgeUnit : Character
{
    protected override TargetRegistrationKind RegistrationKind => TargetRegistrationKind.Projectile;

    public int surge_level = 1;
    public float distance = 1;
    bool Mini=false;
    /// <summary>
    /// 生成后先空转的帧数。给 DeadSoul 这类「先播完一段前摇动画、再炸」的来源用。
    /// 等待放在 surgeunit 自己的协程里而不是发起者身上：发起者（尸体）马上就要被销毁，
    /// 它的协程会一起没掉，而 surgeunit 是独立的根物体，能自己数完这几帧。
    /// </summary>
    private int delayFrames = 0;
    private GameObject W;
    private AnimDecryptPack adp;

    public void BeginSurgeAttack(Character owner, int level, bool mini, int dis, float DMG, Traits _traits, SubTraits _subtraits, AgainstCareer opponentCE, DamageRelatedEffect dre, List<CharacterEffect> enemyEffect, List<AttackType> atkTypes, int delay = 0)
    {
        CharacterTargetManager.Instance.RegisterProjectile(this);
        SetAttackOwner(owner);
        surge_level = level;
        Mini = mini;
        distance = dis / 100f;
        delayFrames = Mathf.Max(0, delay);
        float scaledDamage = Mini ? DMG * 0.2f : DMG;
        realDamage = new int[1] { Mathf.Max(0, Mathf.RoundToInt(scaledDamage)) };
        traits = _traits;
        subtraits = _subtraits;
        againstCareer = opponentCE;
        DRE = dre;
        //
        characterEffects = enemyEffect.Select(e => JsonUtility.FromJson<CharacterEffect>(JsonUtility.ToJson(e))).ToArray();
        foreach (var ef in characterEffects) ef.probability = 100;
        ATKTypes = new List<AttackType> { AttackType.surge };
        for (int i = 0; i < atkTypes.Count; i++) ATKTypes.Add(atkTypes[i]);
        InitializeSurge();
    }

    public override float GetFactor() { return 1; }
    public override void InitializeCharacter() { StartCoroutine(SummonSurge()); }
    public override void SetAttackRange(float near, float far)
    {
        CharacterTargetManager.Instance.SetCharacterAttackRange(this, near, far);
    }
    public override void UpdateAnimation() { }
    private void InitializeSurge()
    {
        string e = Mini ? "minisurge" : "surge";
        e += IsCat() ? string.Empty : "_e";
    }
    private IEnumerator SummonSurge()
    {
        // 前摇：这段时间里本单位已经注册成弹幕，但不会造成任何判定，也还没有生成表现。
        for (int j = 0; j < delayFrames; j++) yield return new WaitForFixedUpdate();

        int sign=IsCat() ? -1 : 1;
        Vector3 basePos = transform.position;
        if (basePos.y < -900) basePos = basePos + new Vector3(0, 1000, 0);
        float surgeX = basePos.x + distance * sign;
        SEnums surgeEffect = IsCat()
            ? (Mini ? SEnums.minisurge : SEnums.surge)
            : (Mini ? SEnums.minisurge_e : SEnums.surge_e);
        AnimationDisplayer ads = EM.InstantiateBattleObject(surgeEffect, surgeX, basePos.y);

        // 固定判定范围(-150,150)
        SetAttackRange(-150, 150);
        transform.position = new Vector3(surgeX, basePos.y, basePos.z);

        for (int j = 0; j < 12; j++) yield return new WaitForFixedUpdate();
        for (int i = 0; i < surge_level; i++)
        {
            // 开了「不生成战斗特效」时 ads 为 null，只是没有美术，下面的判定节奏不变。
            if (ads != null) ads.SetMaanimPointer(1);
            for (int j = 1; j < 21; j++)
            {
                if (j % 10 == 0)
                {
                    // 每10帧判定一次，伤害为1/2
                    ApplyProjectileAttack(0.5f);
                }
                yield return new WaitForFixedUpdate();
            }
        }
        if (ads != null) ads.SetMaanimPointer(2);
        for (int j = 0; j < 30; j++) yield return new WaitForFixedUpdate();
        if (ads != null) EM.RecycleBattleObject(ads, surgeEffect.ToString());
        Destroy(gameObject);
    }
    public override void ReceiveAttack(Character attacker, float DMG, Traits enemyTraits, SubTraits opponentSubtraits, AgainstCareer opponentAC, DamageRelatedEffect dre, List<CharacterEffect> enemyEffect, List<AttackType> atkTypes)
    {

    }

    private void ApplyProjectileAttack(float damageScale)
    {
        CharacterTargetManager.Instance.RefreshTargetsForProjectile(this);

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
