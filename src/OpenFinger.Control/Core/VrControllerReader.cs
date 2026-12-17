using System;
using System.Linq;
using OpenVR.NET;
using Valve.VR;

namespace OpenFinger.Control.Core;

/// <summary>
/// 通过 OpenVR 读取真实手柄（PICO Neo3 等）的 6DoF 姿态。
///
/// 为什么需要：手柄绑在小臂末端时，它的姿态可以当作手背参考。
/// 光学追踪没有 6 轴 IMU 的 yaw 漂移问题，比手背 IMU 稳定得多。
///
/// 实现要点（已实测验证）：
///  - 必须用 VRApplication_Utility 启动。Background 模式会返回 121
///    （"Not starting vrserver for background app"）或长时间阻塞。
///  - 用 OpenVR.NET 的 CVR 属性拿底层 CVRSystem，直接调 GetDeviceToAbsoluteTrackingPose。
///  - 手柄通过 GetControllerRoleForTrackedDeviceIndex 区分左右，
///    比遍历 TrackedDevices 可靠（虚拟控制器会混在里面）。
///  - 初始化失败时静默降级，调用侧回退到 IMU。
/// </summary>
public sealed class VrControllerReader : IDisposable
{
    private VR? _vr;
    private CVRSystem? _system;
    private TrackedDevicePose_t[] _poses = new TrackedDevicePose_t[64];
    private string _lastError = string.Empty;
    private bool _initTried;
    private uint _rightIndex = uint.MaxValue;
    private uint _leftIndex = uint.MaxValue;

    /// <summary>是否已成功连上 OpenVR 运行时。</summary>
    public bool IsAvailable => _vr is not null && _system is not null && _vr.State == VrState.OK;

    /// <summary>最近一次失败原因（成功时为空）。</summary>
    public string LastError => _lastError;

    /// <summary>单个手柄的姿态快照。</summary>
    public readonly record struct Pose(
        bool Valid,
        float X, float Y, float Z,
        float Qw, float Qx, float Qy, float Qz,
        string TrackingState);

    /// <summary>
    /// SteamVR 是否「本来就在运行」。
    ///
    /// 判据：vrmonitor（SteamVR 界面进程）和 vrserver 同时存在。
    /// 只看 vrserver 不够 —— 它可能是别的程序留下的孤儿进程，
    /// 那时 Steam 会显示"正在运行"但实际没有可用会话。
    /// </summary>
    private static bool IsSteamVrAlreadyRunning()
    {
        try
        {
            var hasMonitor = System.Diagnostics.Process.GetProcessesByName("vrmonitor").Length > 0;
            var hasServer = System.Diagnostics.Process.GetProcessesByName("vrserver").Length > 0;
            return hasMonitor && hasServer;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 尝试初始化。失败返回 false，原因写进 LastError。
    /// 不抛异常：调用侧按"没有手柄"降级处理。
    /// </summary>
    public bool TryInitialize()
    {
        if (_initTried)
        {
            return IsAvailable;
        }

        _initTried = true;

        try
        {
            // 关键：绝不主动拉起 vrserver。
            //
            // VRApplication_Utility 模式会顺带启动 vrserver。如果 GUI 先启动，
            // vrserver 就成了孤儿进程：Steam 认为 SteamVR 还在运行，
            // 但用户看不到窗口，任务管理器里也找不到 vrmonitor —— 只能手动 kill。
            //
            // 所以先检查 SteamVR 是否「本来就在跑」（vrmonitor + vrserver 都在），
            // 不在就放弃，让调用侧回退到 IMU。
            if (!IsSteamVrAlreadyRunning())
            {
                _lastError = "SteamVR 未运行（本程序不会主动启动它）";
                return false;
            }

            var vr = new VR();

            if (!vr.IsOpenVrRuntimeInstalled)
            {
                _lastError = "OpenVR 运行时未安装";
                return false;
            }

            if (!vr.IsHeadsetPresent)
            {
                _lastError = "未检测到 HMD（头显未连接或串流未开始）";
                return false;
            }

            // Utility 模式：不接管渲染，但能拿到设备。
            // 实测 Background 会返回 121，Scene 会被 SteamVR Home 抢占。
            if (!vr.TryStart(EVRApplicationType.VRApplication_Utility))
            {
                _lastError = vr.State switch
                {
                    VrState.HeadsetNotDetected => "未检测到 HMD（头显未连接或串流未开始）",
                    VrState.NotInitialized => "OpenVR 未初始化（SteamVR 可能未完全启动，"
                        + "或 OpenFinger 与 SteamVR 权限不一致）",
                    VrState.UnknownError => "OpenVR 启动失败（未知错误）",
                    _ => $"OpenVR 启动失败（{vr.State}）",
                };
                return false;
            }

            _vr = vr;
            _system = vr.CVR;

            if (_system is null)
            {
                _lastError = "拿不到 CVRSystem 接口";
                vr.Exit();
                _vr = null;
                return false;
            }

            // 刷几帧让设备枚举完成
            for (var i = 0; i < 10; i++)
            {
                vr.Update();
            }

            _lastError = string.Empty;
            return true;
        }
        catch (DllNotFoundException)
        {
            _lastError = "找不到 openvr_api.dll";
            return false;
        }
        catch (Exception ex)
        {
            _lastError = $"OpenVR 初始化异常：{ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// 读取左右手柄姿态。任意一侧没有数据时对应项 Valid=false。
    /// </summary>
    public (Pose Left, Pose Right) ReadPoses()
    {
        var empty = new Pose(false, 0, 0, 0, 1, 0, 0, 0, "无数据");

        if (!IsAvailable || _system is null || _vr is null)
        {
            return (empty, empty);
        }

        try
        {
            _vr.Update();
            _system.GetDeviceToAbsoluteTrackingPose(
                ETrackingUniverseOrigin.TrackingUniverseStanding, 0f, _poses);

            // 角色映射每帧刷新一次：手柄可能重连导致索引变化
            _rightIndex = _system.GetTrackedDeviceIndexForControllerRole(ETrackedControllerRole.RightHand);
            _leftIndex = _system.GetTrackedDeviceIndexForControllerRole(ETrackedControllerRole.LeftHand);

            return (ReadOne(_leftIndex, empty), ReadOne(_rightIndex, empty));
        }
        catch
        {
            return (empty, empty);
        }
    }

    private Pose ReadOne(uint index, Pose fallback)
    {
        if (_system is null || index == uint.MaxValue || index >= _poses.Length)
        {
            return fallback;
        }

        if (!_system.IsTrackedDeviceConnected(index))
        {
            return fallback with { TrackingState = "未连接" };
        }

        var pose = _poses[index];
        var m = pose.mDeviceToAbsoluteTracking;
        var (w, x, y, z) = MatrixToQuaternion(m);

        var state = pose.eTrackingResult switch
        {
            ETrackingResult.Running_OK => "运行正常",
            ETrackingResult.Running_OutOfRange => "超出追踪范围",
            ETrackingResult.Calibrating_InProgress => "校准中",
            ETrackingResult.Calibrating_OutOfRange => "校准中，超出范围",
            ETrackingResult.Uninitialized => "未初始化",
            _ => $"状态 {pose.eTrackingResult}",
        };

        if (!pose.bPoseIsValid)
        {
            state += "（姿态无效）";
        }

        return new Pose(
            pose.bPoseIsValid,
            m.m3, m.m7, m.m11,
            w, x, y, z,
            state);
    }

    /// <summary>从 3x4 刚体变换矩阵提取四元数（w,x,y,z）。</summary>
    private static (float W, float X, float Y, float Z) MatrixToQuaternion(HmdMatrix34_t m)
    {
        float m00 = m.m0, m01 = m.m1, m02 = m.m2;
        float m10 = m.m4, m11 = m.m5, m12 = m.m6;
        float m20 = m.m8, m21 = m.m9, m22 = m.m10;

        var trace = m00 + m11 + m22;
        float w, x, y, z;

        if (trace > 0f)
        {
            var s = MathF.Sqrt(trace + 1f) * 2f;
            w = 0.25f * s;
            x = (m21 - m12) / s;
            y = (m02 - m20) / s;
            z = (m10 - m01) / s;
        }
        else if (m00 > m11 && m00 > m22)
        {
            var s = MathF.Sqrt(1f + m00 - m11 - m22) * 2f;
            w = (m21 - m12) / s;
            x = 0.25f * s;
            y = (m01 + m10) / s;
            z = (m02 + m20) / s;
        }
        else if (m11 > m22)
        {
            var s = MathF.Sqrt(1f + m11 - m00 - m22) * 2f;
            w = (m02 - m20) / s;
            x = (m01 + m10) / s;
            y = 0.25f * s;
            z = (m12 + m21) / s;
        }
        else
        {
            var s = MathF.Sqrt(1f + m22 - m00 - m11) * 2f;
            w = (m10 - m01) / s;
            x = (m02 + m20) / s;
            y = (m12 + m21) / s;
            z = 0.25f * s;
        }

        return (w, x, y, z);
    }

    public void Dispose()
    {
        try
        {
            _vr?.Exit();
        }
        catch
        {
        }

        _vr = null;
        _system = null;
    }
}
