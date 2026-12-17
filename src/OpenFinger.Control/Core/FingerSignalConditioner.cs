using System;

namespace OpenFinger.Control.Core;

/// <summary>
/// 单根手指的输出信号调理器：两级 EMA 二阶低通 + 死区（带迟滞）。
///
/// 借鉴「智能仿生手」方案的输出级设计，替代原来的「单级自适应 EMA + 简单死区」：
///
/// 1. 两级 EMA（二阶低通）：
///    第一级用快时间常数保证响应速度，第二级用慢时间常数压住残余抖动。
///    两级级联的滚降比单级更陡，同样的去抖效果下延迟更小。
///    两级都用 1 - exp(-dt / tau) 做帧率无关的系数，1000Hz 和 60Hz 行为一致。
///
/// 2. 死区（带迟滞）：
///    abs(value) 低于下阈值直接视为 0，消除静止时的零点抖动；
///    上阈值到下阈值之间保持上一次的非零值（迟滞），避免在临界点反复跳变。
///    死区作用在滤波之后的值上，这样不会把真实的小幅动作滤掉。
/// </summary>
public sealed class FingerSignalConditioner
{
    // 两级 EMA 时间常数（秒）。快级保响应，慢级压抖动。
    // 参考值：快 12ms（≈83Hz 截止），慢 45ms。原来是单级在 12/60ms 之间切换。
    public double FastTauSeconds { get; set; } = 0.012;
    public double SlowTauSeconds { get; set; } = 0.045;

    // 死区迟滞阈值（归一化 0..1）。
    // 高于 High 视为有信号；低于 Low 归零；两者之间保持上次值。
    public double DeadzoneLow { get; set; } = 0.030;
    public double DeadzoneHigh { get; set; } = 0.055;

    private double _stage1;
    private double _stage2;
    private bool _primed;
    private bool _deadzoneOpen;

    /// <summary>当前死区是否处于「保持」区间（用于诊断）。</summary>
    public bool InDeadzoneHold { get; private set; }

    /// <summary>
    /// 对一个原始信号值做两级 EMA + 死区，返回调理后的值。
    /// </summary>
    /// <param name="raw">这一帧的原始值。</param>
    /// <param name="dtSeconds">距上一帧的时间（秒），会被钳制到 [0.001, 0.25]。</param>
    /// <param name="reset">为 true 时立刻把内部状态同步到 raw（校准/归零后用）。</param>
    public double Filter(double raw, double dtSeconds, bool reset = false)
    {
        if (reset || !_primed)
        {
            _stage1 = raw;
            _stage2 = raw;
            _primed = true;
            _deadzoneOpen = false;
            InDeadzoneHold = false;
            return ApplyDeadzone(raw);
        }

        var dt = Math.Clamp(dtSeconds, 0.001, 0.25);

        // 第一级：快时间常数，保响应
        var fastAlpha = 1.0 - Math.Exp(-dt / Math.Max(FastTauSeconds, 1e-4));
        _stage1 += (raw - _stage1) * fastAlpha;

        // 第二级：慢时间常数，压抖动
        var slowAlpha = 1.0 - Math.Exp(-dt / Math.Max(SlowTauSeconds, 1e-4));
        _stage2 += (_stage1 - _stage2) * slowAlpha;

        return ApplyDeadzone(_stage2);
    }

    /// <summary>
    /// 应用带迟滞（施密特触发）的死区：
    ///   magnitude >= High → 打开，输出当前值；
    ///   magnitude <  Low  → 关闭，输出 0；
    ///   [Low, High)       → 保持上一帧的开/关状态。
    /// 旧实现把状态位当成「上一帧处于过渡区」，导致进入过渡区的第一帧
    /// 反而输出非零、第二帧又归零，小弯曲在边界处会闪烁。
    /// </summary>
    private double ApplyDeadzone(double value)
    {
        var magnitude = Math.Abs(value);

        if (magnitude >= DeadzoneHigh)
        {
            _deadzoneOpen = true;
            InDeadzoneHold = false;
            return value;
        }

        if (magnitude < DeadzoneLow)
        {
            _deadzoneOpen = false;
            InDeadzoneHold = false;
            return 0.0;
        }

        // 迟滞区间：保持上一次状态
        InDeadzoneHold = true;
        return _deadzoneOpen ? value : 0.0;
    }

    /// <summary>重置到指定值（校准 / 归零后调用，避免旧状态污染）。</summary>
    public void Reset(double value = 0.0)
    {
        _stage1 = value;
        _stage2 = value;
        _primed = true;
        _deadzoneOpen = false;
        InDeadzoneHold = false;
    }
}

/// <summary>
/// 五指信号调理器阵列：把 curl / splay 的两级 EMA + 死区状态封装在一起，
/// 替代 MainWindow 里散落的 _imuCurlSmoothed / _imuSplaySmoothed / 自适应 alpha 逻辑。
/// </summary>
public sealed class FingerSignalConditionerSet
{
    private readonly FingerSignalConditioner[] _curl = CreateArray();
    private readonly FingerSignalConditioner[] _splay = CreateArray();

    private static FingerSignalConditioner[] CreateArray()
    {
        var array = new FingerSignalConditioner[5];
        for (var i = 0; i < array.Length; i++)
        {
            array[i] = new FingerSignalConditioner();
        }

        return array;
    }

    /// <summary>
    /// 调理一帧五指 curl / splay。直接改写传入的数组（与原来 SmoothImuOutputs 就地改写一致）。
    /// </summary>
    /// <param name="curl">五指原始 curl，会被改写为调理后的值。</param>
    /// <param name="splay">五指原始 splay，会被改写为调理后的值。</param>
    /// <param name="dtSeconds">距上一帧时间（秒）。</param>
    /// <param name="reset">为 true 时把每根手指状态同步到当前原始值。</param>
    public void Filter(double[] curl, double[] splay, double dtSeconds, bool reset = false)
    {
        for (var i = 0; i < 5; i++)
        {
            curl[i] = _curl[i].Filter(curl[i], dtSeconds, reset);
            splay[i] = _splay[i].Filter(splay[i], dtSeconds, reset);
        }
    }

    /// <summary>重置某一根手指的调理器状态（校准 / 归零后调用）。</summary>
    public void ResetFinger(int finger, double curlValue = 0.0, double splayValue = 0.0)
    {
        if (finger < 0 || finger >= 5)
        {
            return;
        }

        _curl[finger].Reset(curlValue);
        _splay[finger].Reset(splayValue);
    }
}
