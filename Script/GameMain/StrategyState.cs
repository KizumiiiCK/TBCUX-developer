using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 战术档位的运行时状态。
///
/// 为什么不再走 PlayerPrefs：那是落盘存储，而档位是一局之内的战斗状态。
/// 旧实现里每个精英每次攻击结束都要去 PlayerPrefs 读一次，
/// 而且切档后单位要等自己下一次 OnFinishAttack / OnAfterKB 才真正换档
/// （Reload 496 的单位要等 16 秒），所谓「实时切换」名不副实。
/// 现在切档会立刻推给场上所有猫方单位，这也是以后做「切战术弹特效提示」的前置——
/// 否则那个提示会是在谎报。
/// </summary>
public static class StrategyState
{
    private static readonly List<Character> ReusableUnitBuffer = new List<Character>(64);
    private static int current = StrategyConfig.Standard;

    /// <summary>
    /// 当前档位（玩家选的那个）。单个单位实际生效的档位可能被降级，见 <see cref="EffectiveFor"/>。
    /// </summary>
    public static int Current => current;

    /// <summary>每次真正发生变化就 +1。给「只在变化时才重算」的调用方做脏检查用。</summary>
    public static int Version { get; private set; }

    /// <summary>
    /// 档位变化通知。订阅方必须在 OnDisable / OnDestroy 里退订：
    /// 这是 static 事件，MonoBehaviour 不退订就会跨场景泄漏并持有已销毁的对象。
    /// </summary>
    public static event Action<int> Changed;

    /// <summary>
    /// 关闭 Domain Reload（Enter Play Mode Options）时 static 不会自动归零，这里兜一手，
    /// 免得上一次 Play 的档位和订阅者漏到下一次。
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        current = StrategyConfig.Standard;
        Version = 0;
        Changed = null;
        ReusableUnitBuffer.Clear();
    }

    public static void Set(int strategy)
    {
        int clamped = StrategyConfig.Clamp(strategy);
        if (clamped == current) return;
        current = clamped;
        Version++;
        PushToDeployedUnits();
        Changed?.Invoke(clamped);
    }

    /// <summary>
    /// 把当前档位立刻推给场上所有猫方单位。只有精英身上装了 AffectByStrategy，其余单位是空转。
    /// </summary>
    public static void PushToDeployedUnits()
    {
        // 用 Existing 而不是 Instance：Instance 会顺手 new 一个管理器出来，
        // 在没有战斗的场景里点到档位按钮就会留下一个 DontDestroyOnLoad 的空对象。
        CharacterTargetManager manager = CharacterTargetManager.Existing;
        if (manager == null) return;

        int count = manager.FillTeamCharacters(true, ReusableUnitBuffer);
        for (int i = 0; i < count; i++)
        {
            Character character = ReusableUnitBuffer[i];
            if (character == null) continue;
            character.GetPassive<AffectByStrategy>()?.Reapply(character);
        }
        ReusableUnitBuffer.Clear();
    }

    /// <summary>
    /// 给 UI 用：这个单位实际生效的档位，以及它和玩家所选档位不一致的原因。
    /// 静默降级会被当成 bug（「我点了防御它怎么不退」），所以该显示出来。
    /// </summary>
    public static int EffectiveFor(Character character, out StrategyDowngrade reason) =>
        AffectByStrategy.Resolve(character, current, out reason);
}
