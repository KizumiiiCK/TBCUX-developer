using System;
using UnityEngine;

public class DeathMark : E
{
    private PassiveSkill passive;

    public override void EffectInitializer()
    {
        effectName = EffectName.deathmark;
        if (etarget == null) return;

        passive = (PassiveSkill)Activator.CreateInstance(typeof(Aux_DeathMark));
        passive.SetPassiveValues(EffectName.deathmark, 100, duration, intensity);
        etarget.AddPassiveEffect(passive);
        passive.OnAddingAbility(etarget);
    }

    public override void RemoveEffect()
    {
        if (etarget != null)
        {
            if (passive != null) etarget.RemovePassiveEffect(passive);
        }
        passive = null;
    }
}
