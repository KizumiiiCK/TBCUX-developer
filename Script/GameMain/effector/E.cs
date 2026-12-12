using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

public abstract class E : MonoBehaviour
{
    public int duration = 0;
    public int intensity = 0;
    protected EffectName effectName = EffectName.none;
    protected Character etarget;
    protected int slotNum=0;
    /// <summary>
    /// 是否占用角色头上的效果图标槽（effectMarkedSlots）。
    /// 增益类效果（如 Dodge）置 false，否则会把真 debuff 的图标挤偏。
    /// </summary>
    protected virtual bool UsesSlot => true;
    protected Transform EFF;
    private AnimationDisplayer pooledEffectDisplay;
    private bool pooledEffectVisual = false;
    private string pooledEffectName = string.Empty;
    private EffectManager cachedEffectManager;
    private bool effectVisualReleased = false;
    private int activeDurationFrames = 0;
    private LevelController cachedLevelController;
    private string cachedNameCode = string.Empty;
    private bool cachedTracksProficiency;
    private void Start()
    {
        etarget=GetComponent<Character>();
        cachedLevelController = etarget != null ? etarget.levelController : null;
        cachedNameCode = etarget != null ? etarget.NameCode : string.Empty;
        cachedTracksProficiency = etarget != null && etarget.ShouldRecordProficiency();
        cachedEffectManager = etarget != null ? etarget.EM : null;
        if (UsesSlot)
        {
            for(int i = 0; i < etarget.effectMarkedSlots.Length; i++)
            {
                if (!etarget.effectMarkedSlots[i])
                {
                    slotNum = i;
                    etarget.effectMarkedSlots[i] = true;
                    break;
                }
            }
        }
        else slotNum = -1;
        EffectInitializer();
        InstallEffect();
    }
    void FixedUpdate()
    {
        if (duration <= 0)
        {
            Destroy(this);
            return;
        }
        activeDurationFrames++;
        duration--;
    }
    public virtual void EffectInitializer() { }
    public virtual void EffectOperation() { }
    public virtual void RemoveEffect() { }
    public EffectName GetEffectName() => effectName;
    protected void InstallEffect() {
        if (effectName == EffectName.toxic) return;
        string en=string.Empty;
        bool enemy;
        switch (effectName)
        {
            case EffectName.weaken: en = "weaken"; break;
            case EffectName.slow: en = "slow"; break;
            case EffectName.stop: en = "stop"; break;
            case EffectName.curse: en = "curse"; break;
            case EffectName.toxic: en = "toxic"; break;
            case EffectName.lacerate: en = "lacerate"; break; 
            case EffectName.deathmark: en = "death_mark"; break;
            default: break;
        }
        if (etarget.IsCat()) enemy = false;
        else enemy = true;
        string effectVisualName = $"{en}{(enemy ? "_e" : string.Empty)}";
        Vector3 pos = etarget.transform.position + new Vector3((enemy ? -1 : 1) * slotNum * 1.2f, 0, 0);
        EffectManager effectManager = cachedEffectManager != null ? cachedEffectManager : (etarget != null ? etarget.EM : null);
        if (!string.IsNullOrEmpty(en) && etarget != null && effectManager != null)
        {
            AnimationDisplayer ad = effectManager.InstantiateAttachedBattleObject(
                effectVisualName,
                pos,
                etarget.transform,
                worldPositionStays: true,
                playSound: true,
                lifetimeFrames: 0,
                // 持续状态标记（减速/停止/诅咒…），开了「不生成战斗特效」也要留着。
                essential: true);
            if (ad != null)
            {
                pooledEffectDisplay = ad;
                EFF = ad.transform;
                pooledEffectVisual = true;
                pooledEffectName = effectVisualName;
                return;
            }
        }
    }

    private void OnDisable()
    {
        ReleaseEffectVisual();
    }

    protected void OnDestroy()
    {
        ReportEffectDuration();
        RemoveEffect();
        ReleaseEffectVisual();
        if (etarget != null && etarget.effectMarkedSlots != null && slotNum >= 0 && slotNum < etarget.effectMarkedSlots.Length)
        {
            etarget.effectMarkedSlots[slotNum] = false;
        }
    }
    public void SetIntensity(int itst) { intensity = itst; EffectOperation(); }

    protected virtual void ReportEffectDuration()
    {
        if (!cachedTracksProficiency || cachedLevelController == null || activeDurationFrames <= 0) return;
        cachedLevelController.RecordProficency_DebuffSuffered(cachedNameCode, activeDurationFrames);
        //cachedLevelController.RecordProficency_EffectDuration(cachedNameCode, effectName, activeDurationFrames);
    }

    private void ReleaseEffectVisual()
    {
        if (effectVisualReleased) return;
        effectVisualReleased = true;

        AnimationDisplayer ad = pooledEffectDisplay;
        if (ad == null && EFF != null)
        {
            ad = EFF.GetComponent<AnimationDisplayer>();
        }

        if (ad != null)
        {
            EffectManager effectManager = cachedEffectManager != null ? cachedEffectManager : (etarget != null ? etarget.EM : null);
            if (pooledEffectVisual && effectManager != null)
            {
                effectManager.RecycleBattleObject(ad, pooledEffectName);
            }
            else if (ad.gameObject != null)
            {
                Destroy(ad.gameObject);
            }
        }
        else if (EFF != null && EFF.gameObject != null)
        {
            Destroy(EFF.gameObject);
        }

        pooledEffectDisplay = null;
        EFF = null;
    }
}
