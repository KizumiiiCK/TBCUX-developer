using UnityEngine;

/// <summary>
/// 设置页里表现类开关与挑战选项的运行时缓存。
/// NoBattleEffects 要在每次特效生成时判定（一场战斗几千次），
/// PlayerPrefs.GetInt 是 native 调用，不能走在那条路上。
///
/// 挑战选项（NoInstinct / NoProficiency）要求「进关前开才生效」，所以战斗里一律读
/// BattleNoXxx 这组快照，而不是设置值本身，详见 <see cref="BeginBattle"/>。
/// </summary>
public static class GameOptions
{
    private static bool loaded;
    private static bool skipRepeatPlot;
    private static bool noBattleEffects;
    private static bool noBattleEmotion;
    private static bool noPauseInspect;
    private static bool defaultDoubleSpeed;
    private static bool noInstinct;
    private static bool noProficiency;

    // 本关快照：开场时从上面两个设置里拷一份，关内不再跟着改。
    private static bool battleNoInstinct;
    private static bool battleNoProficiency;

    /// <summary>重复挑战已通关的关卡时不播剧情。</summary>
    public static bool SkipRepeatPlot
    {
        get { EnsureLoaded(); return skipRepeatPlot; }
        set { skipRepeatPlot = value; loaded = true; PlayerPrefs.SetInt(UXPref.OptSkipRepeatPlot, value ? 1 : 0); }
    }

    /// <summary>低端机优化：除效果标记外不生成任何战斗特效。</summary>
    public static bool NoBattleEffects
    {
        get { EnsureLoaded(); return noBattleEffects; }
        set { noBattleEffects = value; loaded = true; PlayerPrefs.SetInt(UXPref.OptNoBattleEffects, value ? 1 : 0); }
    }

    /// <summary>不显示战斗表情系统。</summary>
    public static bool NoBattleEmotion
    {
        get { EnsureLoaded(); return noBattleEmotion; }
        set { noBattleEmotion = value; loaded = true; PlayerPrefs.SetInt(UXPref.OptNoBattleEmotion, value ? 1 : 0); }
    }

    /// <summary>禁用暂停时点击单位查看数值。</summary>
    public static bool NoPauseInspect
    {
        get { EnsureLoaded(); return noPauseInspect; }
        set { noPauseInspect = value; loaded = true; PlayerPrefs.SetInt(UXPref.OptNoPauseInspect, value ? 1 : 0); }
    }

    /// <summary>关卡开局和取消暂停后直接进二倍速。</summary>
    public static bool DefaultDoubleSpeed
    {
        get { EnsureLoaded(); return defaultDoubleSpeed; }
        set { defaultDoubleSpeed = value; loaded = true; PlayerPrefs.SetInt(UXPref.OptDefaultDoubleSpeed, value ? 1 : 0); }
    }

    /// <summary>挑战选项：战斗时不叠加本能。</summary>
    public static bool NoInstinct
    {
        get { EnsureLoaded(); return noInstinct; }
        set { noInstinct = value; loaded = true; PlayerPrefs.SetInt(UXPref.OptNoInstinct, value ? 1 : 0); }
    }

    /// <summary>挑战选项：战斗时不给熟练度加成（进度照常记录、照常结算）。</summary>
    public static bool NoProficiency
    {
        get { EnsureLoaded(); return noProficiency; }
        set { noProficiency = value; loaded = true; PlayerPrefs.SetInt(UXPref.OptNoProficiency, value ? 1 : 0); }
    }

    /// <summary>本关是否禁用本能。只认开场快照，关内改设置不影响这一关。</summary>
    public static bool BattleNoInstinct => battleNoInstinct;

    /// <summary>本关是否禁用熟练度加成。只认开场快照，关内改设置不影响这一关。</summary>
    public static bool BattleNoProficiency => battleNoProficiency;

    /// <summary>
    /// 进关时把挑战选项拍成本关快照。之后玩家在暂停菜单里再拨开关，
    /// 只改 PlayerPrefs 和上面的设置值，快照不动，所以正在打的关不受影响。
    /// </summary>
    public static void BeginBattle()
    {
        EnsureLoaded();
        battleNoInstinct = noInstinct;
        battleNoProficiency = noProficiency;
    }

    /// <summary>从 PlayerPrefs 重读。进战斗前调一次，兜住本进程里没经过设置页的情况。</summary>
    public static void Refresh()
    {
        skipRepeatPlot = PlayerPrefs.GetInt(UXPref.OptSkipRepeatPlot, 0) != 0;
        noBattleEffects = PlayerPrefs.GetInt(UXPref.OptNoBattleEffects, 0) != 0;
        noBattleEmotion = PlayerPrefs.GetInt(UXPref.OptNoBattleEmotion, 0) != 0;
        noPauseInspect = PlayerPrefs.GetInt(UXPref.OptNoPauseInspect, 0) != 0;
        defaultDoubleSpeed = PlayerPrefs.GetInt(UXPref.OptDefaultDoubleSpeed, 0) != 0;
        noInstinct = PlayerPrefs.GetInt(UXPref.OptNoInstinct, 0) != 0;
        noProficiency = PlayerPrefs.GetInt(UXPref.OptNoProficiency, 0) != 0;
        loaded = true;
    }

    private static void EnsureLoaded()
    {
        if (!loaded) Refresh();
    }
}
