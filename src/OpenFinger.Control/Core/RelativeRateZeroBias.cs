using System;
using System.Windows.Media.Media3D;

namespace OpenFinger.Control.Core;

/// <summary>
/// 掌指相对角速度零偏观测器（每根手指独立）。
///
/// 借鉴「智能仿生手」方案，替代原来只作用于手背姿态的简易 YawDriftSuppressor：
///
/// 原方案的问题：YawDriftSuppressor 只抑制「手背」这一个传感器的全局 yaw 漂移，
/// 手指相对手掌的漂移它管不到 —— 手指 IMU 自己的零偏会让 curl/splay 在静止时慢慢爬。
///
/// 本方案：对每根手指，观测「手指相对手掌」的角速度（在 rel = conj(hand) ⊗ finger
/// 这个相对坐标系里）。当手指真的相对手掌静止时，这个相对角速度本应是 0，
/// 实测残留的小值就是这根手指的零偏（含手掌漂移的共模分量 + 手指自身漂移）。
///
/// 工作流程：
///   1. 每帧用相邻两帧的 rel 算相对角速度 ω（轴 × 角度 / dt）
///   2. 用滑动窗口判断「相对静止」：|ω| 持续小于阈值
///   3. 静止时用慢速 EMA 估计零偏 bias ← bias + (ω - bias) * α_slow
///   4. 输出校正后的 ω_corrected = ω - bias
///
/// 好处：零偏是在「掌指相对」坐标系里估的，手掌整体转动（哪怕带漂移）不会污染它，
/// 因为手掌转动是共模分量，在 rel 里已经消掉了。这正是 YawDriftSuppressor 做不到的。
/// </summary>
public sealed class RelativeRateZeroBias
{
    // 相对静止判定：|ω| 低于此阈值（度/秒）累计一段时间才算静止
    private const double StillRateDegPerSec = 4.0;
    private const double EnterStillSeconds = 0.6;

    // 零偏估计的学习速率：静止时每秒向观测值收敛的比例。
    // 取慢速（时间常数 ≈ 2 秒），既跟得上零偏漂移，又不会被瞬时抖动带偏。
    private const double BiasTimeConstantSeconds = 2.0;

    // 零偏上限（度/秒）。真实 MEMC 零偏远小于此，钳制防止异常帧把 bias 学飞。
    private const double MaxBiasDegPerSec = 30.0;

    private Quaternion _lastRel = Quaternion.Identity;
    private DateTime _lastUtc = DateTime.MinValue;
    private bool _primed;

    private double _stillSeconds;
    private bool _isStill;

    private Vector3D _biasDegPerSec;   // 估计出的零偏（度/秒，rel 坐标系）
    private Vector3D _lastRateDegPerSec;

    /// <summary>当前是否判定为「相对手掌静止」。</summary>
    public bool IsStill => _isStill;

    /// <summary>已累计的相对静止时长（秒）。</summary>
    public double StillSeconds => _stillSeconds;

    /// <summary>最近一帧的原始相对角速度（度/秒）。</summary>
    public Vector3D LastRateDegPerSec => _lastRateDegPerSec;

    /// <summary>估计出的零偏（度/秒）。静止越久估计越准。</summary>
    public Vector3D BiasDegPerSec => _biasDegPerSec;

    /// <summary>
    /// 喂入这一帧的相对四元数 rel = conj(hand) ⊗ finger，更新零偏估计，
    /// 返回校正后的相对角速度（度/秒）。
    /// </summary>
    public Vector3D Update(Quaternion rel, DateTime utc)
    {
        if (!_primed)
        {
            _lastRel = Normalize(rel);
            _lastUtc = utc;
            _primed = true;
            _lastRateDegPerSec = new Vector3D(0, 0, 0);
            return _lastRateDegPerSec;
        }

        var dt = (utc - _lastUtc).TotalSeconds;
        _lastUtc = utc;

        var current = Normalize(rel);

        // 用相邻两帧 rel 求相对增量旋转：delta = conj(lastRel) ⊗ current
        var invLast = new Quaternion(-_lastRel.X, -_lastRel.Y, -_lastRel.Z, _lastRel.W);
        var delta = Multiply(invLast, current);
        _lastRel = current;

        if (dt < 1e-4)
        {
            return _lastRateDegPerSec - _biasDegPerSec;
        }

        // delta → 角度 + 轴 → 角速度（度/秒）
        // 用 atan2(|v|, |w|) 取短弧：对 w 接近 ±1（小角度）数值最稳
        var vecLength = Math.Sqrt((delta.X * delta.X) + (delta.Y * delta.Y) + (delta.Z * delta.Z));
        var angleDeg = Math.Min(
            2.0 * Math.Atan2(vecLength, Math.Abs(Math.Clamp(delta.W, -1.0, 1.0))),
            180.0);

        var vec = new Vector3D(delta.X, delta.Y, delta.Z);
        var norm = vec.Length;
        var rateDegPerSec = norm > 1e-9
            ? (vec / norm) * (angleDeg / dt)
            : new Vector3D(0, 0, 0);

        _lastRateDegPerSec = rateDegPerSec;

        // 相对静止判定（带滞回：进入阈值低，退出阈值高）
        var magnitude = rateDegPerSec.Length;
        if (magnitude < StillRateDegPerSec)
        {
            _stillSeconds += dt;
        }
        else if (magnitude > StillRateDegPerSec * 2.0)
        {
            _stillSeconds = 0.0;
        }

        _isStill = _stillSeconds >= EnterStillSeconds;

        // 静止时慢速学习零偏
        if (_isStill)
        {
            var alpha = 1.0 - Math.Exp(-dt / BiasTimeConstantSeconds);
            _biasDegPerSec += (rateDegPerSec - _biasDegPerSec) * alpha;

            // 钳制，防止异常帧把零偏学飞
            if (_biasDegPerSec.Length > MaxBiasDegPerSec)
            {
                _biasDegPerSec = (_biasDegPerSec / _biasDegPerSec.Length) * MaxBiasDegPerSec;
            }
        }

        // 输出零偏校正后的角速度
        return rateDegPerSec - _biasDegPerSec;
    }

    /// <summary>重置观测器（校准 / 归零 / 切换手时调用）。</summary>
    public void Reset()
    {
        _lastRel = Quaternion.Identity;
        _lastUtc = DateTime.MinValue;
        _primed = false;
        _stillSeconds = 0.0;
        _isStill = false;
        _biasDegPerSec = new Vector3D(0, 0, 0);
        _lastRateDegPerSec = new Vector3D(0, 0, 0);
    }

    private static Quaternion Normalize(Quaternion q)
    {
        var n = Math.Sqrt((q.W * q.W) + (q.X * q.X) + (q.Y * q.Y) + (q.Z * q.Z));
        return n < 1e-12 ? Quaternion.Identity : new Quaternion(q.X / n, q.Y / n, q.Z / n, q.W / n);
    }

    private static Quaternion Multiply(Quaternion a, Quaternion b)
    {
        return new Quaternion(
            (a.W * b.X) + (a.X * b.W) + (a.Y * b.Z) - (a.Z * b.Y),
            (a.W * b.Y) - (a.X * b.Z) + (a.Y * b.W) + (a.Z * b.X),
            (a.W * b.Z) + (a.X * b.Y) - (a.Y * b.X) + (a.Z * b.W),
            (a.W * b.W) - (a.X * b.X) - (a.Y * b.Y) - (a.Z * b.Z));
    }
}

/// <summary>五指相对角速度零偏观测器阵列。</summary>
public sealed class RelativeRateZeroBiasSet
{
    private readonly RelativeRateZeroBias[] _fingers = CreateArray();

    private static RelativeRateZeroBias[] CreateArray()
    {
        var array = new RelativeRateZeroBias[5];
        for (var i = 0; i < array.Length; i++)
        {
            array[i] = new RelativeRateZeroBias();
        }

        return array;
    }

    public RelativeRateZeroBias this[int finger] => _fingers[finger];

    /// <summary>重置全部五指（校准 / 归零 / 切换手时调用）。</summary>
    public void ResetAll()
    {
        for (var i = 0; i < _fingers.Length; i++)
        {
            _fingers[i].Reset();
        }
    }
}
