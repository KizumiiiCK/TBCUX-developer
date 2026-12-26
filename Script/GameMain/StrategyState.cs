using System;
using UnityEngine;

/// <summary>
/// 战术档位的运行时状态。
///
/// 为什么不再走 PlayerPrefs：那是落盘存储，而档位是一局之内的战斗状态。
/// 切档只改这里的当前值并通知 UI。场上单位不在切档时重刷，
/// 而是在自己的下一次 OnFinishAttack / OnAfterKB 里读取 <see cref="Current"/>。
/// </summary>
public static class StrategyState
{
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
    }

    public static void Set(int strategy)
    {
        int clamped = StrategyConfig.Clamp(strategy);
        if (clamped == current) return;
        current = clamped;
        Version++;
        Changed?.Invoke(clamped);
    }

    /// <summary>
    /// 给 UI 用：这个单位实际生效的档位，以及它和玩家所选档位不一致的原因。
    /// 静默降级会被当成 bug（「我点了防御它怎么不退」），所以该显示出来。
    /// </summary>
    public static int EffectiveFor(Character character, out StrategyDowngrade reason) =>
        AffectByStrategy.Resolve(character, current, out reason);
}
