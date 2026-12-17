using System;
using System.Windows.Media.Media3D;

namespace OpenFinger.Control.Core;

/// <summary>
/// 手背姿态的 yaw 漂移抑制（参考 SlimeVR 的 RestDetector + StayAligned）。
///
/// 6 轴 IMU 的 yaw 不可观测，会持续漂移。SlimeVR 的做法是：
///   1. 静止检测（RestDetector）：姿态变化小于阈值并持续一段时间 → 判定静止
///   2. 静止时锁定当前姿态作为参考（lockedRotation）
///   3. 每帧把当前 yaw 朝参考缓慢拉回（BMI160 用 0.40°/s 的校正速率）
///
/// 本实现对「手背」这一个传感器做同样的事，但加了两个针对手套的约束：
///   - 只在「手指接近伸直」时校正：手指弯曲说明手在活动，此时校正会吃掉真实动作
///   - 手掌真实转动超过 unlock 阈值时立刻解锁，重新学习参考
/// </summary>
public sealed class YawDriftSuppressor
{
    // ── 静止检测参数（照 SlimeVR StayAlignedDefaults） ──
    private const double RestMaxRotationDeg = 2.0;
    private const double EnterRestSeconds = 1.0;
    private const double EnterMovingSeconds = 3.0;

    // ── yaw 校正速率（BMI160 在 SlimeVR 里归为 IMU_BAD = 0.40°/s） ──
    private const double YawCorrectionDegPerSec = 0.40;

    // ── 手套专用：超过这个角度认为手掌真的转了，解除锁定 ──
    private const double UnlockRotationDeg = 25.0;

    private enum RestState
    {
        Moving,
        AtRest,
        RecentlyAtRest,
    }

    private RestState _state = RestState.Moving;
    private DateTime _stateStartUtc = DateTime.UtcNow;
    private DateTime _lastRotationUtc = DateTime.UtcNow;
    private Quaternion _lastRotation = Quaternion.Identity;
    private DateTime _lastUpdateUtc = DateTime.UtcNow;

    /// <summary>静止时锁定的姿态，null 表示未锁定。</summary>
    private Quaternion? _lockedRotation;

    /// <summary>累计施加的 yaw 校正量，用于诊断。</summary>
    public double AccumulatedCorrectionDeg { get; private set; }

    /// <summary>当前是否处于静止锁定状态。</summary>
    public bool IsLocked => _lockedRotation.HasValue;

    /// <summary>最近一次判定的状态名，用于界面显示。</summary>
    public string StateName => _state switch
    {
        RestState.AtRest => "静止锁定",
        RestState.RecentlyAtRest => "刚离开静止",
        _ => "运动中",
    };

    public void Reset()
    {
        _state = RestState.Moving;
        _stateStartUtc = DateTime.UtcNow;
        _lastRotationUtc = DateTime.UtcNow;
        _lastRotation = Quaternion.Identity;
        _lastUpdateUtc = DateTime.UtcNow;
        _lockedRotation = null;
        AccumulatedCorrectionDeg = 0.0;
    }

    /// <summary>
    /// 对一帧手背姿态做 yaw 漂移抑制，返回修正后的姿态。
    /// </summary>
    /// <param name="hand">当前手背姿态（世界系）。</param>
    /// <param name="fingersStraight">手指是否接近伸直。只有伸直时才做校正。</param>
    public Quaternion Suppress(Quaternion hand, bool fingersStraight)
    {
        var now = DateTime.UtcNow;
        var dt = (now - _lastUpdateUtc).TotalSeconds;
        _lastUpdateUtc = now;

        // 时间跳变（暂停、断线重连）时重置，避免一次性施加过大的校正
        if (dt <= 0 || dt > 0.5)
        {
            _state = RestState.Moving;
            _stateStartUtc = now;
            _lastRotation = hand;
            _lastRotationUtc = now;
            _lockedRotation = null;
            return hand;
        }

        UpdateRestState(hand, now);

        if (_state != RestState.AtRest || !fingersStraight)
        {
            // 不在静止，或手指在弯曲：不校正，并清掉锁定（手指一动就重新学）
            if (!fingersStraight)
            {
                _lockedRotation = null;
            }

            return hand;
        }

        if (_lockedRotation is null)
        {
            _lockedRotation = hand;
            return hand;
        }

        // 手掌真的转了？解锁并重新学习
        var drift = AngleBetween(_lockedRotation.Value, hand);
        if (drift > UnlockRotationDeg)
        {
            _lockedRotation = hand;
            _state = RestState.RecentlyAtRest;
            _stateStartUtc = now;
            return hand;
        }

        // 把 yaw 朝锁定姿态拉回一小步
        var correction = YawCorrectionDegPerSec * dt;
        if (correction <= 0)
        {
            return hand;
        }

        var t = (float)Math.Min(1.0, correction / Math.Max(drift, 0.0001));
        var blended = Slerp(hand, _lockedRotation.Value, t);
        AccumulatedCorrectionDeg += correction;
        return blended;
    }

    private void UpdateRestState(Quaternion hand, DateTime now)
    {
        // RECENTLY_AT_REST 超过 enterMovingTime 才算真正 MOVING
        if (_state == RestState.RecentlyAtRest
            && (now - _stateStartUtc).TotalSeconds > EnterMovingSeconds)
        {
            _state = RestState.Moving;
            _stateStartUtc = now;
            _lastRotation = hand;
            _lastRotationUtc = now;
        }

        var delta = AngleBetween(_lastRotation, hand);

        switch (_state)
        {
            case RestState.Moving:
            case RestState.RecentlyAtRest:
                if (delta > RestMaxRotationDeg)
                {
                    _lastRotation = hand;
                    _lastRotationUtc = now;
                }
                else if ((now - _lastRotationUtc).TotalSeconds > EnterRestSeconds)
                {
                    _state = RestState.AtRest;
                    _stateStartUtc = now;
                    _lastRotation = hand;
                    _lastRotationUtc = now;
                }

                break;

            case RestState.AtRest:
                if (delta > RestMaxRotationDeg)
                {
                    _state = RestState.RecentlyAtRest;
                    _stateStartUtc = now;
                    _lastRotation = hand;
                    _lastRotationUtc = now;
                }

                break;
        }
    }

    /// <summary>两个四元数之间的旋转角（度）。</summary>
    public static double AngleBetween(Quaternion a, Quaternion b)
    {
        var dot = (a.W * b.W) + (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);
        return 2.0 * Math.Acos(Math.Clamp(Math.Abs(dot), 0.0, 1.0)) * 180.0 / Math.PI;
    }

    /// <summary>球面插值（t=0 返回 a，t=1 返回 b）。</summary>
    private static Quaternion Slerp(Quaternion a, Quaternion b, float t)
    {
        var dot = (a.W * b.W) + (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

        // q 与 -q 是同一旋转，取近端插值
        if (dot < 0)
        {
            b = new Quaternion(-b.X, -b.Y, -b.Z, -b.W);
            dot = -dot;
        }

        float wa, wb;
        if (dot > 0.9995f)
        {
            // 夹角极小，线性插值足够
            wa = 1f - t;
            wb = t;
        }
        else
        {
            // WPF 的 Quaternion 分量是 double，所以这里统一用 double 计算再转 float
            var theta = (float)Math.Acos(Math.Clamp(dot, -1.0, 1.0));
            var sinTheta = (float)Math.Sin(theta);
            wa = (float)Math.Sin((1.0 - t) * theta) / sinTheta;
            wb = (float)Math.Sin(t * theta) / sinTheta;
        }

        var q = new Quaternion(
            (wa * a.X) + (wb * b.X),
            (wa * a.Y) + (wb * b.Y),
            (wa * a.Z) + (wb * b.Z),
            (wa * a.W) + (wb * b.W));
        q.Normalize();
        return q;
    }
}
