using System.Windows.Media.Media3D;
using OpenFinger.Control.Core;

namespace OpenFinger.Control;

/// <summary>
/// IMU 两姿态校准：手指向前伸直 → 握拳（弯曲到底）。
///
/// 伸直那一步记下每根手指相对手背的姿态，作为 0 点（同时消掉 IMU 安装角）；
/// 握拳那一步给出 1 点。运行时把实测角度线性映射到 0..1 交给驱动。
///
/// 不要求 6 颗 IMU 全在：只有手背 + 任意几根手指时，就只校准那几根，
/// 其余手指继续走原来的自动基线换算。
/// </summary>
public partial class MainWindow
{
    private static readonly string[] ImuFingerNames = { "拇指", "食指", "中指", "无名指", "小指" };

    private ImuHandCalibration? _imuCalibration;
    private bool _imuCalibrationLoaded;
    private bool _imuCalibrationRunning;

    private async void OnImuCalibrationRequested(object? sender, EventArgs e)
    {
        await RunImuCalibrationAsync();
    }

    /// <summary>
    /// 「伸直归零」：参考 SlimeVR 的 Reset 思路。
    ///
    /// 不重做完整三步校准，只把「当前姿态」重新设成伸直参考（Ref），
    /// 弯曲轴和量程维持不变。用来快速消掉累积漂移，或 IMU 轻微移位后的重新对零。
    /// </summary>
    private async void OnImuZeroRequested(object? sender, EventArgs e)
    {
        if (_imuCalibrationRunning)
        {
            return;
        }

        EnsureImuCalibrationLoaded();

        var calibration = _imuCalibration;
        if (calibration is null || ValidFingerCount(calibration) == 0)
        {
            ImuPageView?.SetCalibrationState(
                false,
                "还没有校准数据：请先做一次完整校准，之后才能用「伸直归零」。",
                null);
            return;
        }

        _imuCalibrationRunning = true;
        try
        {
            for (var remain = 2; remain >= 1; remain--)
            {
                ImuPageView?.SetCalibrationState(true, null, $"保持五指伸直、手掌平放不动 — {remain} 秒");
                await Task.Delay(1000);
            }

            // 倒计时结束后要先采样（等手稳定最多 3 秒），
            // 必须更新提示，否则界面一直停在"1 秒"，看起来像卡死。
            ImuPageView?.SetCalibrationState(true, null, "正在采样，请保持姿势不动…");
            await Task.Delay(150);

            // v10：不用四元数。重新记录伸直姿态的加速度倾斜零点，并清空陀螺积分状态，
            // 下一帧积分会以新的零点从 0 开始。
            if (calibration.Fingers.Any(f => f.Valid && f.HasGyroAxis && f.HasMount))
            {
                TryGetCurrentAccelUnit(
                    out var straightHandAcc, out var straightFingerAcc,
                    out var handOk, out var fingerOk);
                var updatedV10 = 0;
                for (var finger = 0; finger < calibration.Fingers.Count && finger < 5; finger++)
                {
                    var entry = calibration.Fingers[finger];
                    if (!entry.Valid || !entry.HasGyroAxis || !entry.HasMount)
                    {
                        continue;
                    }

                    var mount = MakeQuat(entry.MountW, entry.MountX, entry.MountY, entry.MountZ);
                    mount.Normalize();
                    var bendAxis = new Vector3D(entry.GyroAxisX, entry.GyroAxisY, entry.GyroAxisZ);
                    if (bendAxis.Length > 1e-6)
                    {
                        bendAxis.Normalize();
                        if (handOk && fingerOk[finger])
                        {
                            var fingerInHand = RotateVector(mount, straightFingerAcc[finger]);
                            if (TryComputeTiltRawDeg(straightHandAcc, fingerInHand, bendAxis, out var rawTilt))
                            {
                                entry.TiltZeroDeg = rawTilt;
                            }

                            if (entry.HasGyroSplayAxis)
                            {
                                var splayAxis = new Vector3D(
                                    entry.GyroSplayAxisX, entry.GyroSplayAxisY, entry.GyroSplayAxisZ);
                                if (splayAxis.Length > 1e-6
                                    && TryComputeTiltRawDeg(straightHandAcc, fingerInHand, splayAxis, out var rawSplay))
                                {
                                    entry.SplayTiltZeroDeg = rawSplay;
                                }
                            }
                        }
                    }

                    updatedV10++;
                }

                if (updatedV10 == 0)
                {
                    ImuPageView?.SetCalibrationState(false, "归零失败：没有可用的 v10 校准数据。", null);
                    return;
                }

                calibration.CalibratedUtc = DateTime.UtcNow;
                ImuCalibrationStore.Save(calibration);
                _imuCalibration = calibration;
                _imuCalibrationLoaded = true;
                RefreshImuAxisRuntimeConfig();
                ResetImuCurlRuntime();
                UpdateImuCalibrationSummary();
                ImuPageView?.SetCalibrationState(
                    false,
                    $"已归零（{updatedV10} 根手指）：当前伸直姿态设为倾斜零点，弯曲/张开积分清零。",
                    null);
                return;
            }

            // 关键：直接用「当前缓存的 6 路四元数」算 rel 存 Ref，
            // 与运行时 UpdateImuSplay 用的是同一份 _quatW[]，保证零点和运行完全同源。
            // 之前的采样函数做窗口平均，静置时也会引入偏差（实测 rawAfterStore 40~123°）。
            var sample = SampleCurrentCalibrationRelativeQuaternions(out var refHand);
            if (sample is null)
            {
                ImuPageView?.SetCalibrationState(false, "归零失败：没有收到手背 IMU 的数据。", null);
                return;
            }

            var updated = 0;
            for (var finger = 0; finger < calibration.Fingers.Count && finger < sample.Length; finger++)
            {
                var entry = calibration.Fingers[finger];
                if (!entry.Valid || sample[finger] is null)
                {
                    continue;
                }

                var q = sample[finger]!.Value;
                // 改参考姿态必须同时把弯曲轴 / 张开轴搬到新参考系，
                // 只换 Ref 不搬轴会让投影随漂移逐渐归零（"归零后手指不弯/越弯越直"）。
                RebaseReference(entry, q);

                // 记下当前手背原始姿态：后续 yaw 偏置 ψ 更新时据此把 Ref 搬到新坐标系。
                // 旧版存档（无 RefHand）也会在这里补上，从而开始启用 yaw 补偿。
                refHand.Normalize();
                entry.RefHandW = refHand.W;
                entry.RefHandX = refHand.X;
                entry.RefHandY = refHand.Y;
                entry.RefHandZ = refHand.Z;
                entry.YawBiasDeg = _imuYawOffsetRad[finger] * 180.0 / Math.PI;
                updated++;
            }

            if (updated == 0)
            {
                ImuPageView?.SetCalibrationState(false, "归零失败：没有采到任何手指的数据。", null);
                return;
            }

            // 决定性诊断：刚存完 Ref，立刻再采一帧复算 raw。
            // 如果这里 raw≈0 但运行时的 BURST raw 很大 → Ref 之后被改了或 rel 变了；
            // 如果这里 raw 就很大 → 存的 Ref 和采的 rel 不匹配（代码 bug）。
            var verify = SampleCurrentCalibrationRelativeQuaternions();
            if (verify is not null)
            {
                for (var i = 0; i < 5 && i < calibration.Fingers.Count; i++)
                {
                    var calEntry = calibration.Fingers[i];
                    if (!calEntry.Valid || verify[i] is null)
                    {
                        continue;
                    }

                    var refQ = MakeQuat(calEntry.RefW, calEntry.RefX, calEntry.RefY, calEntry.RefZ);
                    refQ.Normalize();
                    var toRef = MultiplyQuat(ConjugateQuat(refQ), verify[i]!.Value);
                    var deg = SignedAngleDegrees(toRef, new System.Windows.Media.Media3D.Vector3D(calEntry.AxisX, calEntry.AxisY, calEntry.AxisZ));
                    System.IO.File.AppendAllText(
                        System.IO.Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "OpenFinger", "preview_debug.log"),
                        $"{DateTime.Now:HH:mm:ss.fff} ZEROVERIFY f{i + 1} rawAfterStore={deg:F1} "
                        + $"refW={refQ.W:F2} relW={verify[i]!.Value.W:F2}{Environment.NewLine}");
                }
            }

            calibration.CalibratedUtc = DateTime.UtcNow;
            ImuCalibrationStore.Save(calibration);
            _imuCalibration = calibration;
            _imuCalibrationLoaded = true;

            // 把所有弯曲相关的运行状态清掉（展开 + 自适应量程 + 基线）。
            // 只清展开状态不够：残留的量程会让校准完的伸直手指显示成弯曲。
            ResetImuCurlRuntime();

            UpdateImuCalibrationSummary();
            ImuPageView?.SetCalibrationState(
                false,
                $"已归零（{updated} 根手指）：当前姿态被设为伸直参考，弯曲轴和量程保持不变。",
                null);
        }
        finally
        {
            _imuCalibrationRunning = false;
        }
    }

    private void EnsureImuCalibrationLoaded()
    {
        if (_imuCalibrationLoaded)
        {
            return;
        }

        _imuCalibrationLoaded = true;
        var side = ResolveImuHandSide();
        _imuCalibration = ImuCalibrationStore.Load(side);
        RefreshImuAxisRuntimeConfig();
        InitializeImuYawOffsetsFromCalibration();
        UpdateImuCalibrationSummary();
    }

    private static int ValidFingerCount(ImuHandCalibration? calibration)
        => calibration?.Fingers.Count(f => f.Valid) ?? 0;

    /// <summary>
    /// 求手柄安装偏移：手柄坐标系 → 手背坐标系 的固定旋转。
    ///
    /// 手柄横绑在手腕外侧，与掌骨之间差一个固定角度。
    /// 用户做「伸直」校准的这一刻，手背 IMU 和手柄都拿到了稳定姿态，
    /// 于是 mount = conj(controller) ⊗ handImu，之后运行时
    ///   hand = controller ⊗ mount
    /// 就能把光学姿态换算成手背姿态。
    ///
    /// 手柄不可用时跳过，mount 保持单位四元数（运行时退化为直接用控制器姿态）。
    /// </summary>
    private void TryCalibrateControllerMount(ImuHandCalibration calibration)
    {
        try
        {
            if (_vrControllerReader is null || !_vrControllerReader.IsAvailable)
            {
                return;
            }

            var (left, right) = _vrControllerReader.ReadPoses();
            var pose = IsLeftSide(calibration.Side) ? left : right;
            if (!pose.Valid)
            {
                return;
            }

            // 手背 IMU 当前姿态
            if (!_quatSeen[0] || (DateTime.UtcNow - _quatUpdatedUtc[0]).TotalSeconds > 2.0)
            {
                return;
            }

            var handImu = MakeQuat(_quatW[0], _quatX[0], _quatY[0], _quatZ[0]);
            if (handImu.W * handImu.W + handImu.X * handImu.X
                + handImu.Y * handImu.Y + handImu.Z * handImu.Z < 1e-9)
            {
                return;
            }

            handImu.Normalize();

            var controller = MakeQuat(pose.Qw, pose.Qx, pose.Qy, pose.Qz);
            controller.Normalize();

            // mount = conj(controller) ⊗ handImu
            var mount = MultiplyQuat(ConjugateQuat(controller), handImu);
            mount.Normalize();

            calibration.ControllerMountW = mount.W;
            calibration.ControllerMountX = mount.X;
            calibration.ControllerMountY = mount.Y;
            calibration.ControllerMountZ = mount.Z;

            ImuCalibrationStore.Save(calibration);
        }
        catch
        {
            // 求不出来就保持单位旋转，不影响主流程
        }
    }

    private static string DescribeValidFingers(ImuHandCalibration calibration)
    {
        var names = new List<string>();
        for (var finger = 0; finger < calibration.Fingers.Count && finger < ImuFingerNames.Length; finger++)
        {
            if (calibration.Fingers[finger].Valid)
            {
                names.Add(ImuFingerNames[finger]);
            }
        }

        return names.Count == 0 ? "无" : string.Join("、", names);
    }

    private void UpdateImuCalibrationSummary()
    {
        if (ImuPageView is null)
        {
            return;
        }

        if (_imuCalibration is null || ValidFingerCount(_imuCalibration) == 0)
        {
            ImuPageView.SetCalibrationState(false, "未校准：弯曲量按连接后的自动基线换算。", null);
            return;
        }

        var valid = _imuCalibration.Fingers.Where(f => f.Valid).ToList();
        var sideName = _imuCalibration.Side == "left" ? "左手" : "右手";
        var splayFingers = valid.Count(f => f.HasSplayAxis);
        var message = $"已校准（{sideName}，{valid.Count} 根手指：{DescribeValidFingers(_imuCalibration)}）"
                      + $" {_imuCalibration.CalibratedUtc.ToLocalTime():MM-dd HH:mm}："
                      + $"握拳 {valid.Average(f => f.FistDeg):F0}°"
                      + (splayFingers > 0 ? $" / 张开 {valid.Average(f => f.SplayDeg):F0}°" : " / 张开轴未校准")
                      + "。";
        if (valid.Any(f => !f.HasGyroAxis))
        {
            message += " 这是旧版校准存档（没有陀螺轴/加速度倾斜标定），请重新做一次完整校准，否则手指仍在用旧算法。";
        }

        // 每根手指的具体角度，方便判断哪根装反了/幅度太小
        var perFinger = new List<string>();
        for (var finger = 0; finger < _imuCalibration.Fingers.Count && finger < ImuFingerNames.Length; finger++)
        {
            var item = _imuCalibration.Fingers[finger];
            if (!item.Valid)
            {
                continue;
            }

            perFinger.Add($"{ImuFingerNames[finger]} 握拳{item.FistDeg:F0}°"
                          + (item.HasSplayAxis ? $"/张开{item.SplayDeg:F0}°" : "/-"));
        }

        if (perFinger.Count > 0)
        {
            message += Environment.NewLine + string.Join("   ", perFinger);
        }

        ImuPageView.SetCalibrationState(false, message, null);
    }

    private async Task RunImuCalibrationAsync()
    {
        if (_imuCalibrationRunning)
        {
            return;
        }

        _imuCalibrationRunning = true;
        try
        {
            var page = ImuPageView;
            if (page is null)
            {
                return;
            }

            var steps = new (string Title, string Detail)[]
            {
                ("① 手指伸直并转动手腕", "五指并拢伸直，手腕带动整只手缓慢上下左右转动，手指不要弯"),
                ("② 握拳", "用力握拳到底并保持手腕稳定，不要转动手腕"),
                ("③ 五指张开", "五指尽量向两侧分开，手腕保持稳定，手掌保持平"),
            };

            var mounts = new Quaternion[5];
            var mountPsiDeg = new double[5];
            var mountValid = new bool[5];

            // ── ① 转腕标定安装旋转 R_m（手指机体系 → 手背机体系） ──
            var mountResult = await CollectMountCalibrationAsync(steps[0].Title, steps[0].Detail);
            if (mountResult is null)
            {
                page.SetCalibrationState(
                    false,
                    "校准失败：没有采到足够的转腕角速度数据，或手指没有保持伸直。确认已刷写带角速度/加速度上报的新固件后重试。",
                    null);
                return;
            }

            mounts = mountResult.Value.Mounts;
            mountPsiDeg = mountResult.Value.PsiDeg;
            mountValid = mountResult.Value.Valid;

            // 伸直姿态的加速度重力方向：稍后结合弯曲/张开轴求倾斜零点
            page.SetCalibrationState(true, null, "① 手指伸直：请保持伸直不动，正在记录参考…");
            await Task.Delay(250);
            var straightAccOk = TryGetCurrentAccelUnit(
                out var straightHandAcc, out var straightFingerAcc,
                out var straightHandOk, out var straightFingerOk);

            // ── ② 握拳：整个 3 秒过程持续采两颗陀螺仪，找弯曲轴并积分握拳角 ──
            var fistSamples = await CollectGyroPairSamplesAsync(
                TimeSpan.FromSeconds(3.0), steps[1].Title, steps[1].Detail);

            var bendAxisHand = new Vector3D[5];
            var bendAxisFinger = new Vector3D[5];
            var fistDeg = new double[5];
            var bendValid = new bool[5];
            var weak = new List<string>();
            for (var finger = 0; finger < 5; finger++)
            {
                if (!mountValid[finger])
                {
                    continue;
                }

                if (!TryComputeBendAxis(fistSamples[finger], mounts[finger],
                        out var axisHand, out var axisFinger, out var angleDeg)
                    || angleDeg < 8.0 || angleDeg > 260.0)
                {
                    weak.Add($"{ImuFingerNames[finger]}（握拳 {angleDeg:F0}°）");
                    continue;
                }

                bendAxisHand[finger] = axisHand;
                bendAxisFinger[finger] = axisFinger;
                fistDeg[finger] = angleDeg;
                bendValid[finger] = true;
            }

            // ── ③ 五指张开：垂直于弯曲轴的角速度方向就是张开轴 ──
            var spreadSamples = await CollectGyroPairSamplesAsync(
                TimeSpan.FromSeconds(3.0), steps[2].Title, steps[2].Detail);

            var splayAxisHand = new Vector3D[5];
            var splayAxisFinger = new Vector3D[5];
            var splayDeg = new double[5];
            var hasSplay = new bool[5];
            for (var finger = 0; finger < 5; finger++)
            {
                if (!bendValid[finger])
                {
                    continue;
                }

                if (TryComputeSplayAxis(spreadSamples[finger], mounts[finger],
                        bendAxisHand[finger], bendAxisFinger[finger],
                        out var sAxisHand, out var sAxisFinger, out var sAngleDeg)
                    && sAngleDeg >= 8.0 && sAngleDeg <= 120.0)
                {
                    splayAxisHand[finger] = sAxisHand;
                    splayAxisFinger[finger] = sAxisFinger;
                    splayDeg[finger] = sAngleDeg;
                    hasSplay[finger] = true;
                }
            }

            if (!bendValid.Any(flag => flag))
            {
                page.SetCalibrationState(
                    false,
                    "校准失败：没有采到有效的握拳角速度数据（手背或手指没有在线，或握拳幅度太小）。确认手套在线后重试。",
                    null);
                return;
            }

            var side = ResolveImuHandSide();
            var calibration = new ImuHandCalibration { Side = side, CalibratedUtc = DateTime.UtcNow };
            for (var finger = 0; finger < 5; finger++)
            {
                if (!bendValid[finger])
                {
                    calibration.Fingers.Add(new ImuFingerCalibration { Valid = false });
                    continue;
                }

                // 校准时伸直姿态下，两颗加速度计绕轴的重力倾斜角作为零点
                var tiltZeroDeg = 0.0;
                var splayTiltZeroDeg = 0.0;
                if (straightHandOk && straightFingerOk[finger])
                {
                    var fingerAccInHand = RotateVector(mounts[finger], straightFingerAcc[finger]);
                    if (TryComputeTiltRawDeg(straightHandAcc, fingerAccInHand,
                            bendAxisHand[finger], out var rawTilt))
                    {
                        tiltZeroDeg = rawTilt;
                    }

                    if (hasSplay[finger]
                        && TryComputeTiltRawDeg(straightHandAcc, fingerAccInHand,
                            splayAxisHand[finger], out var rawSplayTilt))
                    {
                        splayTiltZeroDeg = rawSplayTilt;
                    }
                }

                calibration.Fingers.Add(new ImuFingerCalibration
                {
                    Valid = true,
                    // v10 主路径字段
                    MountW = mounts[finger].W,
                    MountX = mounts[finger].X,
                    MountY = mounts[finger].Y,
                    MountZ = mounts[finger].Z,
                    GyroAxisX = bendAxisHand[finger].X,
                    GyroAxisY = bendAxisHand[finger].Y,
                    GyroAxisZ = bendAxisHand[finger].Z,
                    GyroSplayAxisX = hasSplay[finger] ? splayAxisHand[finger].X : 0.0,
                    GyroSplayAxisY = hasSplay[finger] ? splayAxisHand[finger].Y : 0.0,
                    GyroSplayAxisZ = hasSplay[finger] ? splayAxisHand[finger].Z : 0.0,
                    TiltZeroDeg = tiltZeroDeg,
                    SplayTiltZeroDeg = splayTiltZeroDeg,
                    YawBiasDeg = mountPsiDeg[finger],
                    SplayDeg = splayDeg[finger],
                    OpenDeg = 0.0,
                    FistDeg = fistDeg[finger],
                });
            }

            ImuCalibrationStore.Save(calibration);
            _imuCalibration = calibration;
            _imuCalibrationLoaded = true;
            RefreshImuAxisRuntimeConfig();

            // 顺手求出手柄安装偏移（手柄系 → 手背系）。
            // 此刻用户正保持伸直姿态，手背 IMU 和手柄都有稳定数据，
            // 直接用「手背姿态 ⊗ conj(手柄姿态)」得到固定旋转。
            TryCalibrateControllerMount(calibration);

            // 校准完成后清掉所有弯曲运行状态（展开 + 自适应量程 + 基线），
            // 否则校准期间握拳积累的量程/展开值会让校准完的伸直手指显示成弯曲。
            ResetImuYawOffsetsAfterCalibration();
            ResetImuCurlRuntime();
            UpdateImuCalibrationSummary();

            var valid = calibration.Fingers.Where(f => f.Valid).ToList();
            var splayCount = valid.Count(f => f.HasGyroSplayAxis);
            var summary = $"已校准（{(side == "left" ? "左手" : "右手")}，{valid.Count} 根手指："
                          + $"{DescribeValidFingers(calibration)}）"
                          + $" {calibration.CalibratedUtc.ToLocalTime():MM-dd HH:mm}："
                          + $"握拳 {valid.Average(f => f.FistDeg):F0}°"
                          + (splayCount > 0 ? $"，张开轴 {splayCount} 根" : "，张开轴未标定")
                          + "。";

            if (valid.Count < 5)
            {
                summary += " 其余手指未采到有效动作，未启用。";
            }

            if (weak.Count > 0)
            {
                summary += $" 未采到有效动作的手指：{string.Join("、", weak)}。";
            }

            page.SetCalibrationState(false, summary, null);
        }
        finally
        {
            _imuCalibrationRunning = false;
        }
    }

    /// <summary>校准采样用：一帧里手背/手指陀螺角速度向量（rad/s）与采样间隔（秒）。</summary>
    private readonly struct GyroPairSample
    {
        public readonly double Dt;
        public readonly Vector3D Hand;
        public readonly Vector3D Finger;

        public GyroPairSample(double dt, Vector3D hand, Vector3D finger)
        {
            Dt = dt;
            Hand = hand;
            Finger = finger;
        }
    }

    /// <summary>读取当前最新一帧加速度向量并单位化（用于校准倾斜零点/归零）。</summary>
    private bool TryGetCurrentAccelUnit(
        out Vector3D handUnit,
        out Vector3D[] fingerUnit,
        out bool handOk,
        out bool[] fingerOk)
    {
        handUnit = default;
        fingerUnit = new Vector3D[5];
        fingerOk = new bool[5];

        var ax = new double[6];
        var ay = new double[6];
        var az = new double[6];
        var seen = new bool[6];
        var valid = new bool[6];
        var ageOk = new bool[6];
        var now = DateTime.UtcNow;
        lock (_quatLock)
        {
            for (var ch = 0; ch < 6; ch++)
            {
                ax[ch] = _quatAx[ch];
                ay[ch] = _quatAy[ch];
                az[ch] = _quatAz[ch];
                seen[ch] = _quatSeen[ch];
                valid[ch] = _quatAccValid[ch];
                ageOk[ch] = _quatUpdatedUtc[ch] != DateTime.MinValue
                            && (now - _quatUpdatedUtc[ch]).TotalSeconds <= 2.0;
            }
        }

        handOk = false;
        if (seen[0] && valid[0] && ageOk[0])
        {
            var v = new Vector3D(ax[0], ay[0], az[0]);
            var mag = v.Length;
            if (mag > 0.70 && mag < 1.30)
            {
                handUnit = v / mag;
                handOk = true;
            }
        }

        for (var i = 0; i < 5; i++)
        {
            var ch = i + 1;
            if (!seen[ch] || !valid[ch] || !ageOk[ch])
            {
                continue;
            }

            var v = new Vector3D(ax[ch], ay[ch], az[ch]);
            var mag = v.Length;
            if (mag > 0.70 && mag < 1.30)
            {
                fingerUnit[i] = v / mag;
                fingerOk[i] = true;
            }
        }

        return handOk;
    }

    /// <summary>
    /// 在指定时长内持续采样手背+五指角速度（约 40Hz），用于从动作里学关节轴并积分角度。
    /// 同时刷新倒计时提示。
    /// </summary>
    private async Task<List<GyroPairSample>[]> CollectGyroPairSamplesAsync(
        TimeSpan duration,
        string title,
        string detail)
    {
        var lists = new List<GyroPairSample>[5];
        for (var i = 0; i < 5; i++)
        {
            lists[i] = new List<GyroPairSample>();
        }

        var start = DateTime.UtcNow;
        var deadline = start + duration;
        var last = start;
        var lastShown = -1;
        while (true)
        {
            var now = DateTime.UtcNow;
            if (now >= deadline)
            {
                break;
            }

            var remain = Math.Max(1, (int)Math.Ceiling((deadline - now).TotalSeconds));
            if (remain != lastShown)
            {
                lastShown = remain;
                ImuPageView?.SetCalibrationState(true, null, $"{title}：{detail} — {remain} 秒");
            }

            var gx = new double[6];
            var gy = new double[6];
            var gz = new double[6];
            var seen = new bool[6];
            var gyroValid = new bool[6];
            var ageOk = new bool[6];
            lock (_quatLock)
            {
                for (var ch = 0; ch < 6; ch++)
                {
                    gx[ch] = _quatGx[ch];
                    gy[ch] = _quatGy[ch];
                    gz[ch] = _quatGz[ch];
                    seen[ch] = _quatSeen[ch];
                    gyroValid[ch] = _quatGyroValid[ch];
                    ageOk[ch] = _quatUpdatedUtc[ch] != DateTime.MinValue
                                && (now - _quatUpdatedUtc[ch]).TotalSeconds <= 0.5;
                }
            }

            var elapsed = Math.Clamp((now - last).TotalSeconds, 0.005, 0.10);
            last = now;
            if (seen[0] && gyroValid[0] && ageOk[0])
            {
                var h = new Vector3D(gx[0], gy[0], gz[0]);
                for (var finger = 0; finger < 5; finger++)
                {
                    var ch = finger + 1;
                    if (!seen[ch] || !gyroValid[ch] || !ageOk[ch])
                    {
                        continue;
                    }

                    var f = new Vector3D(gx[ch], gy[ch], gz[ch]);
                    lists[finger].Add(new GyroPairSample(elapsed, h, f));
                }
            }

            await Task.Delay(25);
        }

        return lists;
    }

    private static Vector3D DominantEigenVector(double[,] covariance, out double maxEigenValue)
    {
        maxEigenValue = 0.0;
        var vecs = new double[3, 3];
        var vals = new double[3];
        JacobiEigenSym3(covariance, vecs, vals);
        var best = 0;
        for (var i = 1; i < 3; i++)
        {
            if (vals[i] > vals[best])
            {
                best = i;
            }
        }

        maxEigenValue = vals[best];
        var v = new Vector3D(vecs[0, best], vecs[1, best], vecs[2, best]);
        if (v.Length < 1e-6)
        {
            return new Vector3D(0, 0, 0);
        }

        v.Normalize();
        return v;
    }

    /// <summary>
    /// 从握拳过程样本求弯曲轴（手背系/手指机体系）和握拳角：
    ///  1) 在手腕基本静止的帧里对 finger 陀螺向量做协方差主轴 → 手指机体系弯曲轴 n_f；
    ///  2) 映射到手背系 n_h = R_m·n_f；
    ///  3) 对全过程积分 θ = Σ(ω_f·n_f - ω_h·n_h)dt，符号保证握拳为正。
    /// </summary>
    private static bool TryComputeBendAxis(
        IReadOnlyList<GyroPairSample> samples,
        Quaternion mount,
        out Vector3D axisHand,
        out Vector3D axisFinger,
        out double angleDeg)
    {
        axisHand = default;
        axisFinger = default;
        angleDeg = 0.0;
        if (samples is null || samples.Count < 3)
        {
            return false;
        }

        var found = false;
        var candidate = new Vector3D(0, 0, 0);
        var handLimits = new[] { 0.6, 1.5, 100.0 };
        foreach (var limit in handLimits)
        {
            var cov = new double[3, 3];
            var count = 0;
            foreach (var s in samples)
            {
                if (s.Hand.Length > limit || s.Finger.Length < 0.20)
                {
                    continue;
                }

                var f = s.Finger;
                cov[0, 0] += f.X * f.X * s.Dt;
                cov[0, 1] += f.X * f.Y * s.Dt;
                cov[0, 2] += f.X * f.Z * s.Dt;
                cov[1, 1] += f.Y * f.Y * s.Dt;
                cov[1, 2] += f.Y * f.Z * s.Dt;
                cov[2, 2] += f.Z * f.Z * s.Dt;
                count++;
            }

            if (count < 5)
            {
                continue;
            }

            cov[1, 0] = cov[0, 1];
            cov[2, 0] = cov[0, 2];
            cov[2, 1] = cov[1, 2];
            var axis = DominantEigenVector(cov, out var maxEig);
            if (maxEig > 1e-5 && axis.Length > 1e-6)
            {
                candidate = axis;
                found = true;
                break;
            }
        }

        if (!found)
        {
            return false;
        }

        var axisF = candidate;
        var axisH = RotateVector(mount, axisF);
        if (axisH.Length < 1e-6)
        {
            return false;
        }

        axisH.Normalize();

        var sum = 0.0;
        foreach (var s in samples)
        {
            sum += (Vector3D.DotProduct(s.Finger, axisF)
                    - Vector3D.DotProduct(s.Hand, axisH)) * s.Dt;
        }

        if (sum < 0.0)
        {
            axisF = -axisF;
            axisH = -axisH;
            sum = -sum;
        }

        angleDeg = sum * 180.0 / Math.PI;
        if (!double.IsFinite(angleDeg) || angleDeg < 0.5)
        {
            return false;
        }

        axisFinger = axisF;
        axisHand = axisH;
        return true;
    }

    /// <summary>
    /// 从张开过程样本求张开轴：取手指角速度中垂直于弯曲轴的分量的协方差主轴，
    /// 映射到手背系并重新正交化到弯曲轴；积分得到张开角（张开方向为正）。
    /// </summary>
    private static bool TryComputeSplayAxis(
        IReadOnlyList<GyroPairSample> samples,
        Quaternion mount,
        Vector3D bendAxisHand,
        Vector3D bendAxisFinger,
        out Vector3D splayAxisHand,
        out Vector3D splayAxisFinger,
        out double splayDeg)
    {
        splayAxisHand = default;
        splayAxisFinger = default;
        splayDeg = 0.0;
        if (samples is null || samples.Count < 3)
        {
            return false;
        }

        var found = false;
        var candidate = new Vector3D(0, 0, 0);
        var handLimits = new[] { 0.6, 1.5, 100.0 };
        foreach (var limit in handLimits)
        {
            var cov = new double[3, 3];
            var count = 0;
            foreach (var s in samples)
            {
                if (s.Hand.Length > limit || s.Finger.Length < 0.15)
                {
                    continue;
                }

                var perp = s.Finger - (bendAxisFinger * Vector3D.DotProduct(s.Finger, bendAxisFinger));
                if (perp.Length < 0.10)
                {
                    continue;
                }

                cov[0, 0] += perp.X * perp.X * s.Dt;
                cov[0, 1] += perp.X * perp.Y * s.Dt;
                cov[0, 2] += perp.X * perp.Z * s.Dt;
                cov[1, 1] += perp.Y * perp.Y * s.Dt;
                cov[1, 2] += perp.Y * perp.Z * s.Dt;
                cov[2, 2] += perp.Z * perp.Z * s.Dt;
                count++;
            }

            if (count < 5)
            {
                continue;
            }

            cov[1, 0] = cov[0, 1];
            cov[2, 0] = cov[0, 2];
            cov[2, 1] = cov[1, 2];
            var axis = DominantEigenVector(cov, out var maxEig);
            if (maxEig > 1e-5 && axis.Length > 1e-6)
            {
                candidate = axis;
                found = true;
                break;
            }
        }

        if (!found)
        {
            return false;
        }

        var mF = candidate - (bendAxisFinger * Vector3D.DotProduct(candidate, bendAxisFinger));
        if (mF.Length < 1e-5)
        {
            return false;
        }

        mF.Normalize();
        var mH = RotateVector(mount, mF);
        mH -= bendAxisHand * Vector3D.DotProduct(mH, bendAxisHand);
        if (mH.Length < 1e-5)
        {
            return false;
        }

        mH.Normalize();
        mF = RotateVector(ConjugateQuat(mount), mH);
        if (mF.Length < 1e-5)
        {
            return false;
        }

        mF.Normalize();

        var sum = 0.0;
        foreach (var s in samples)
        {
            sum += (Vector3D.DotProduct(s.Finger, mF)
                    - Vector3D.DotProduct(s.Hand, mH)) * s.Dt;
        }

        if (sum < 0.0)
        {
            mF = -mF;
            mH = -mH;
            sum = -sum;
        }

        splayDeg = sum * 180.0 / Math.PI;
        if (!double.IsFinite(splayDeg) || splayDeg < 0.5)
        {
            return false;
        }

        splayAxisHand = mH;
        splayAxisFinger = mF;
        return true;
    }

    /// <summary>
    /// 方案 2 安装标定：手指保持伸直，用手腕带动整只手在 3 秒内做多方向转动。
    /// 对每根手指采集 (ω_hand, ω_finger) 向量对；刚体同步转动时两者只差一个固定旋转
    ///   ω_hand = R_m · ω_finger
    /// 用 Kabsch/SVD 解出 R_m（手指 IMU 机体系 → 手背 IMU 机体系）。
    /// 同时用当前伸直姿态求世界 yaw 偏置 ψ：C = q_hand ⊗ R_m ⊗ conj(q_finger)，取绕世界 Z 的 yaw。
    /// </summary>
    private async Task<(Quaternion[] Mounts, double[] PsiDeg, bool[] Valid)?> CollectMountCalibrationAsync(
        string title,
        string detail)
    {
        var handVecs = new List<Vector3D>[5];
        var fingerVecs = new List<Vector3D>[5];
        for (var i = 0; i < 5; i++)
        {
            handVecs[i] = new List<Vector3D>();
            fingerVecs[i] = new List<Vector3D>();
        }

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(3.0);
        var lastShownRemain = -1;
        while (DateTime.UtcNow < deadline)
        {
            var remain = Math.Max(1, (int)Math.Ceiling((deadline - DateTime.UtcNow).TotalSeconds));
            if (remain != lastShownRemain)
            {
                lastShownRemain = remain;
                ImuPageView?.SetCalibrationState(true, null, $"{title}：{detail} — {remain} 秒");
            }

            var seen = new bool[6];
            var gyroValid = new bool[6];
            var gx = new double[6];
            var gy = new double[6];
            var gz = new double[6];
            var ageSec = new double[6];
            var now = DateTime.UtcNow;
            lock (_quatLock)
            {
                for (var ch = 0; ch < 6; ch++)
                {
                    seen[ch] = _quatSeen[ch];
                    gyroValid[ch] = _quatGyroValid[ch];
                    gx[ch] = _quatGx[ch];
                    gy[ch] = _quatGy[ch];
                    gz[ch] = _quatGz[ch];
                    ageSec[ch] = _quatUpdatedUtc[ch] == DateTime.MinValue
                        ? 999.0
                        : (now - _quatUpdatedUtc[ch]).TotalSeconds;
                }
            }

            if (seen[0] && ageSec[0] <= 0.5 && gyroValid[0])
            {
                var h = new Vector3D(gx[0], gy[0], gz[0]);
                var hMag = h.Length;
                if (hMag >= 0.25 && hMag <= 12.0)
                {
                    for (var finger = 0; finger < 5; finger++)
                    {
                        var ch = finger + 1;
                        if (!seen[ch] || ageSec[ch] > 0.5 || !gyroValid[ch])
                        {
                            continue;
                        }

                        var f = new Vector3D(gx[ch], gy[ch], gz[ch]);
                        var fMag = f.Length;
                        if (fMag < 0.15 || fMag > 12.0)
                        {
                            continue;
                        }

                        // 刚体转动时两路角速度模长相同；差异过大说明这根手指正在相对手背弯/晃。
                        if (Math.Abs(hMag - fMag) > Math.Max(0.12, 0.25 * hMag))
                        {
                            continue;
                        }

                        handVecs[finger].Add(h);
                        fingerVecs[finger].Add(f);
                    }
                }
            }

            await Task.Delay(25);
        }

        // 取最新伸直姿态算 ψ
        double hw = 1, hx = 0, hy = 0, hz = 0;
        bool handSeen;
        var seenF = new bool[5];
        var fw = new double[5];
        var fx = new double[5];
        var fy = new double[5];
        var fz = new double[5];
        lock (_quatLock)
        {
            handSeen = _quatSeen[0];
            hw = _quatW[0]; hx = _quatX[0]; hy = _quatY[0]; hz = _quatZ[0];
            for (var i = 0; i < 5; i++)
            {
                seenF[i] = _quatSeen[i + 1];
                fw[i] = _quatW[i + 1]; fx[i] = _quatX[i + 1];
                fy[i] = _quatY[i + 1]; fz[i] = _quatZ[i + 1];
            }
        }

        if (!handSeen || (hw * hw + hx * hx + hy * hy + hz * hz) <= 1e-9)
        {
            return null;
        }

        var handQ = MakeQuat(hw, hx, hy, hz);
        handQ.Normalize();

        var mounts = new Quaternion[5];
        var psiDeg = new double[5];
        var valid = new bool[5];
        var okCount = 0;
        for (var finger = 0; finger < 5; finger++)
        {
            mounts[finger] = System.Windows.Media.Media3D.Quaternion.Identity;
            if (!seenF[finger] || handVecs[finger].Count < 15
                || !TrySolveMountRotation(handVecs[finger], fingerVecs[finger], out var mount))
            {
                continue;
            }

            valid[finger] = true;
            mounts[finger] = mount;
            okCount++;

            var fq = MakeQuat(fw[finger], fx[finger], fy[finger], fz[finger]);
            if (fq.W * fq.W + fq.X * fq.X + fq.Y * fq.Y + fq.Z * fq.Z > 1e-9)
            {
                fq.Normalize();
                var c = MultiplyQuat(MultiplyQuat(handQ, mount), ConjugateQuat(fq));
                c.Normalize();
                psiDeg[finger] = YawDegrees(c);
            }

            lock (_imuGyroLock)
            {
                _imuRelGyro[finger] = mount;
                _imuRelGyroValid[finger] = true;
                _imuFusionStillSec[finger] = 0.0;
                _imuFusionLastUtc[finger] = DateTime.UtcNow;
            }
        }

        if (okCount == 0)
        {
            return null;
        }

        return (mounts, psiDeg, valid);
    }

    /// <summary>由角速度向量对求解 R（ω_hand = R·ω_finger），带一轮离群点剔除。</summary>
    private static bool TrySolveMountRotation(
        IReadOnlyList<Vector3D> handVecs,
        IReadOnlyList<Vector3D> fingerVecs,
        out Quaternion mount)
    {
        mount = System.Windows.Media.Media3D.Quaternion.Identity;
        if (!SolveMountOnce(handVecs, fingerVecs, out var first, out var rms, out var diversity))
        {
            return false;
        }

        if (rms <= 0.25 && diversity >= 0.15)
        {
            mount = first;
            return true;
        }

        // 离群点剔除后再解一次
        var filter = Math.Max(0.10, rms * 2.2);
        var h2 = new List<Vector3D>();
        var f2 = new List<Vector3D>();
        for (var i = 0; i < handVecs.Count && i < fingerVecs.Count; i++)
        {
            var err = RotateVector(first, fingerVecs[i]) - handVecs[i];
            if (err.Length <= filter)
            {
                h2.Add(handVecs[i]);
                f2.Add(fingerVecs[i]);
            }
        }

        if (h2.Count < 12)
        {
            return false;
        }

        if (!SolveMountOnce(h2, f2, out var second, out rms, out diversity))
        {
            return false;
        }

        if (rms > 0.6 || diversity < 0.12)
        {
            return false;
        }

        mount = second;
        return true;
    }

    private static bool SolveMountOnce(
        IReadOnlyList<Vector3D> handVecs,
        IReadOnlyList<Vector3D> fingerVecs,
        out Quaternion mount,
        out double rms,
        out double diversity)
    {
        mount = System.Windows.Media.Media3D.Quaternion.Identity;
        rms = double.MaxValue;
        diversity = 0.0;
        var n = Math.Min(handVecs.Count, fingerVecs.Count);
        if (n < 3)
        {
            return false;
        }

        // M = Σ f·hᵀ；ω_hand ≈ R·ω_finger
        var m = new double[3, 3];
        for (var i = 0; i < n; i++)
        {
            var f = fingerVecs[i];
            var h = handVecs[i];
            m[0, 0] += f.X * h.X; m[0, 1] += f.X * h.Y; m[0, 2] += f.X * h.Z;
            m[1, 0] += f.Y * h.X; m[1, 1] += f.Y * h.Y; m[1, 2] += f.Y * h.Z;
            m[2, 0] += f.Z * h.X; m[2, 1] += f.Z * h.Y; m[2, 2] += f.Z * h.Z;
        }

        // A = Mᵀ M
        var a = new double[3, 3];
        for (var r = 0; r < 3; r++)
        {
            for (var c = 0; c < 3; c++)
            {
                a[r, c] = (m[0, r] * m[0, c]) + (m[1, r] * m[1, c]) + (m[2, r] * m[2, c]);
            }
        }

        var vecs = new double[3, 3];
        var vals = new double[3];
        JacobiEigenSym3(a, vecs, vals);

        // 特征值/特征向量按降序
        var order = new[] { 0, 1, 2 };
        Array.Sort(order, (x, y) => vals[y].CompareTo(vals[x]));
        var v = new Vector3D[3];
        for (var k = 0; k < 3; k++)
        {
            var idx = order[k];
            v[k] = new Vector3D(vecs[0, idx], vecs[1, idx], vecs[2, idx]);
        }

        var s0 = Math.Sqrt(Math.Max(vals[order[0]], 0.0));
        var s1 = Math.Sqrt(Math.Max(vals[order[1]], 0.0));
        if (s0 < 1e-6 || s1 < 1e-6)
        {
            return false;
        }

        diversity = s1 / s0;
        if (diversity < 0.10)
        {
            return false;
        }

        // U 列 = M·v / σ
        var u0 = RotateByMatrix(m, v[0]) / s0;
        var u1raw = RotateByMatrix(m, v[1]) / s1;
        if (u0.Length < 0.5 || u1raw.Length < 0.5)
        {
            return false;
        }

        u0.Normalize();
        u1raw -= u0 * Vector3D.DotProduct(u1raw, u0);
        if (u1raw.Length < 1e-6)
        {
            return false;
        }

        var u1 = u1raw;
        u1.Normalize();
        var u2 = Vector3D.CrossProduct(u0, u1);
        var v2 = Vector3D.CrossProduct(v[0], v[1]);
        if (v2.Length < 1e-6)
        {
            return false;
        }

        v2.Normalize();
        var u = new[] { u0, u1, u2 };
        var vv = new[] { v[0], v[1], v2 };

        // R = V Uᵀ
        var vr = new double[3, 3];
        var ur = new double[3, 3];
        for (var k = 0; k < 3; k++)
        {
            vr[0, k] = vv[k].X; vr[1, k] = vv[k].Y; vr[2, k] = vv[k].Z;
            ur[0, k] = u[k].X; ur[1, k] = u[k].Y; ur[2, k] = u[k].Z;
        }

        var rmat = new double[3, 3];
        for (var r = 0; r < 3; r++)
        {
            for (var c = 0; c < 3; c++)
            {
                rmat[r, c] = (vr[r, 0] * ur[c, 0]) + (vr[r, 1] * ur[c, 1]) + (vr[r, 2] * ur[c, 2]);
            }
        }

        mount = QuaternionFromRotationMatrix(rmat);
        mount.Normalize();

        var sum = 0.0;
        for (var i = 0; i < n; i++)
        {
            var err = RotateVector(mount, fingerVecs[i]) - handVecs[i];
            sum += err.LengthSquared;
        }

        rms = Math.Sqrt(sum / n);
        return true;
    }

    private static Vector3D RotateByMatrix(double[,] m, Vector3D v)
        => new(
            (m[0, 0] * v.X) + (m[0, 1] * v.Y) + (m[0, 2] * v.Z),
            (m[1, 0] * v.X) + (m[1, 1] * v.Y) + (m[1, 2] * v.Z),
            (m[2, 0] * v.X) + (m[2, 1] * v.Y) + (m[2, 2] * v.Z));

    /// <summary>3×3 对称矩阵 Jacobi 特征分解：a = V diag(values) Vᵀ。</summary>
    private static void JacobiEigenSym3(double[,] input, double[,] vectors, double[] values)
    {
        var a = (double[,])input.Clone();
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                vectors[i, j] = i == j ? 1.0 : 0.0;
            }
        }

        for (var sweep = 0; sweep < 60; sweep++)
        {
            var p = 0;
            var q = 1;
            var max = Math.Abs(a[0, 1]);
            if (Math.Abs(a[0, 2]) > max) { p = 0; q = 2; max = Math.Abs(a[0, 2]); }
            if (Math.Abs(a[1, 2]) > max) { p = 1; q = 2; max = Math.Abs(a[1, 2]); }
            if (max < 1e-14)
            {
                break;
            }

            var app = a[p, p];
            var aqq = a[q, q];
            var apq = a[p, q];
            var phi = 0.5 * Math.Atan2(2.0 * apq, aqq - app);
            var c = Math.Cos(phi);
            var s = Math.Sin(phi);

            for (var k = 0; k < 3; k++)
            {
                if (k == p || k == q)
                {
                    continue;
                }

                var akp = a[k, p];
                var akq = a[k, q];
                a[k, p] = a[p, k] = (c * akp) - (s * akq);
                a[k, q] = a[q, k] = (s * akp) + (c * akq);
            }

            a[p, p] = (c * c * app) - (2.0 * s * c * apq) + (s * s * aqq);
            a[q, q] = (s * s * app) + (2.0 * s * c * apq) + (c * c * aqq);
            a[p, q] = a[q, p] = 0.0;

            for (var k = 0; k < 3; k++)
            {
                var vkp = vectors[k, p];
                var vkq = vectors[k, q];
                vectors[k, p] = (c * vkp) - (s * vkq);
                vectors[k, q] = (s * vkp) + (c * vkq);
            }
        }

        for (var i = 0; i < 3; i++)
        {
            values[i] = a[i, i];
        }
    }

    private static Quaternion QuaternionFromRotationMatrix(double[,] m)
    {
        var trace = m[0, 0] + m[1, 1] + m[2, 2];
        double w, x, y, z;
        if (trace > 0.0)
        {
            var s = Math.Sqrt(trace + 1.0) * 2.0;
            w = 0.25 * s;
            x = (m[2, 1] - m[1, 2]) / s;
            y = (m[0, 2] - m[2, 0]) / s;
            z = (m[1, 0] - m[0, 1]) / s;
        }
        else if (m[0, 0] > m[1, 1] && m[0, 0] > m[2, 2])
        {
            var s = Math.Sqrt(1.0 + m[0, 0] - m[1, 1] - m[2, 2]) * 2.0;
            w = (m[2, 1] - m[1, 2]) / s;
            x = 0.25 * s;
            y = (m[0, 1] + m[1, 0]) / s;
            z = (m[0, 2] + m[2, 0]) / s;
        }
        else if (m[1, 1] > m[2, 2])
        {
            var s = Math.Sqrt(1.0 + m[1, 1] - m[0, 0] - m[2, 2]) * 2.0;
            w = (m[0, 2] - m[2, 0]) / s;
            x = (m[0, 1] + m[1, 0]) / s;
            y = 0.25 * s;
            z = (m[1, 2] + m[2, 1]) / s;
        }
        else
        {
            var s = Math.Sqrt(1.0 + m[2, 2] - m[0, 0] - m[1, 1]) * 2.0;
            w = (m[1, 0] - m[0, 1]) / s;
            x = (m[0, 2] + m[2, 0]) / s;
            y = (m[1, 2] + m[2, 1]) / s;
            z = 0.25 * s;
        }

        var q = MakeQuat(w, x, y, z);
        q.Normalize();
        return q;
    }

    /// <summary>采一小段陀螺积分后的相对姿态（半球对齐平均）。</summary>
    private async Task<Quaternion?[]?> SampleIntegratedRelativeQuaternionsAsync(TimeSpan window)
    {
        var relW = new double[5];
        var relX = new double[5];
        var relY = new double[5];
        var relZ = new double[5];
        var relSamples = new int[5];

        var deadline = DateTime.UtcNow + window;
        while (DateTime.UtcNow < deadline)
        {
            var q = new Quaternion[5];
            var valid = new bool[5];
            lock (_imuGyroLock)
            {
                for (var i = 0; i < 5; i++)
                {
                    valid[i] = _imuRelGyroValid[i];
                    q[i] = _imuRelGyro[i];
                }
            }

            for (var finger = 0; finger < 5; finger++)
            {
                if (!valid[finger])
                {
                    continue;
                }

                var relative = q[finger];
                var norm = Math.Sqrt((relative.W * relative.W) + (relative.X * relative.X)
                                     + (relative.Y * relative.Y) + (relative.Z * relative.Z));
                if (!double.IsFinite(norm) || norm < 1e-9)
                {
                    continue;
                }

                var dot = (relW[finger] * relative.W) + (relX[finger] * relative.X)
                          + (relY[finger] * relative.Y) + (relZ[finger] * relative.Z);
                var sign = dot < 0 ? -1.0 : 1.0;
                relW[finger] += sign * relative.W;
                relX[finger] += sign * relative.X;
                relY[finger] += sign * relative.Y;
                relZ[finger] += sign * relative.Z;
                relSamples[finger]++;
            }

            await Task.Delay(20);
        }

        if (relSamples.All(count => count == 0))
        {
            return null;
        }

        var result = new Quaternion?[5];
        for (var finger = 0; finger < 5; finger++)
        {
            if (relSamples[finger] == 0)
            {
                continue;
            }

            var rel = MakeQuat(relW[finger], relX[finger], relY[finger], relZ[finger]);
            rel.Normalize();
            result[finger] = rel;
        }

        return result;
    }

    /// <summary>当前帧陀螺积分相对姿态（校准伸直参考 / 归零用）。</summary>
    private Quaternion?[]? SampleCurrentIntegratedRelativeQuaternions(out Quaternion hand)
    {
        hand = default;
        double hw, hx, hy, hz;
        var seen = new bool[6];
        var ageOk = new bool[6];
        var now = DateTime.UtcNow;
        lock (_quatLock)
        {
            hw = _quatW[0]; hx = _quatX[0]; hy = _quatY[0]; hz = _quatZ[0];
            for (var ch = 0; ch < 6; ch++)
            {
                seen[ch] = _quatSeen[ch];
                ageOk[ch] = _quatUpdatedUtc[ch] != DateTime.MinValue
                            && (now - _quatUpdatedUtc[ch]).TotalSeconds <= 2.0;
            }
        }

        if (!seen[0] || !ageOk[0] || (hw * hw + hx * hx + hy * hy + hz * hz) <= 1e-9)
        {
            return null;
        }

        var handQ = MakeQuat(hw, hx, hy, hz);
        handQ.Normalize();
        hand = handQ;

        var result = new Quaternion?[5];
        lock (_imuGyroLock)
        {
            for (var finger = 0; finger < 5; finger++)
            {
                if (!_imuRelGyroValid[finger] || !seen[finger + 1] || !ageOk[finger + 1])
                {
                    continue;
                }

                var rel = _imuRelGyro[finger];
                rel.Normalize();
                result[finger] = rel;
            }
        }

        return result.Any(item => item is not null) ? result : null;
    }

    /// <summary>
    /// 按校准版本选择采样源：v9（有 Mount）用陀螺积分相对姿态，旧版退回绝对四元数。
    /// </summary>
    private Quaternion?[]? SampleCurrentCalibrationRelativeQuaternions(out Quaternion hand)
    {
        var hasMount = _imuCalibration is not null
                       && _imuCalibration.Fingers.Any(item => item.Valid && item.HasMount);
        return hasMount
            ? SampleCurrentIntegratedRelativeQuaternions(out hand)
            : SampleCurrentRelativeQuaternions(out hand);
    }

    private Quaternion?[]? SampleCurrentCalibrationRelativeQuaternions()
        => SampleCurrentCalibrationRelativeQuaternions(out _);

    /// <summary>采多次，取「相对参考姿态转动幅度最大」的一次（陀螺积分版）。</summary>
    private async Task<Quaternion?[]?> SamplePeakIntegratedRelativeQuaternionsAsync(
        Quaternion?[] reference,
        TimeSpan windowPerAttempt,
        int attempts)
    {
        Quaternion?[]? best = null;
        var bestScore = -1.0;

        for (var i = 0; i < attempts; i++)
        {
            var sample = await SampleIntegratedRelativeQuaternionsAsync(windowPerAttempt);
            if (sample is null)
            {
                continue;
            }

            var score = 0.0;
            var count = 0;
            for (var finger = 0; finger < 5; finger++)
            {
                if (reference[finger] is null || sample[finger] is null)
                {
                    continue;
                }

                var rel = MultiplyQuat(ConjugateQuat(reference[finger]!.Value), sample[finger]!.Value);
                var w = Math.Abs(rel.W);
                score += 2.0 * Math.Acos(Math.Clamp(w, 0.0, 1.0)) * 180.0 / Math.PI;
                count++;
            }

            if (count == 0)
            {
                continue;
            }

            score /= count;
            if (score > bestScore)
            {
                bestScore = score;
                best = sample;
            }
        }

        return best;
    }

    /// <summary>
    /// 采多次，取「相对参考姿态转动幅度最大」的一次。
    ///
    /// 握拳 / 五指张开这类动作，用户很难在采样窗口里精确保持住：
    /// 单次 350ms 平均很容易只采到中间状态（实测出现过握拳量不到 20°、
    /// 五根手指全部被判无效兜底成 60° 的情况）。
    /// 这里改为在一段时间内反复采样，挑转动最大的那一次，对时机更宽容。
    /// </summary>
    private async Task<Quaternion?[]?> SamplePeakRelativeQuaternionsAsync(
        Quaternion?[] reference,
        TimeSpan windowPerAttempt,
        int attempts)
    {
        Quaternion?[]? best = null;
        var bestScore = -1.0;

        for (var i = 0; i < attempts; i++)
        {
            var sample = await SampleRelativeQuaternionsAsync(windowPerAttempt);
            if (sample is null)
            {
                continue;
            }

            var score = 0.0;
            var count = 0;
            for (var finger = 0; finger < 5; finger++)
            {
                if (reference[finger] is null || sample[finger] is null)
                {
                    continue;
                }

                var rel = MultiplyQuat(ConjugateQuat(reference[finger]!.Value), sample[finger]!.Value);
                // 四元数转角：θ = 2·acos(|w|)
                var w = Math.Abs(rel.W);
                score += 2.0 * Math.Acos(Math.Clamp(w, 0.0, 1.0)) * 180.0 / Math.PI;
                count++;
            }

            if (count == 0)
            {
                continue;
            }

            score /= count;
            if (score > bestScore)
            {
                bestScore = score;
                best = sample;
            }
        }

        return best;
    }

    /// <summary>
    /// 等手真正稳定后再采样：连续若干帧 rel 变化都很小才认定为伸直姿态。
    ///
    /// 为什么需要：点「伸直归零」那一下手往往还在动，350ms 平均会把
    /// 运动中的姿态存成 Ref，归零后 raw 立刻就是几十度（实测 71/130/-86）。
    /// 这里等到相对姿态静止（每帧变化 &lt; 1°，连续 8 帧）才取最后一帧，
    /// 保证存下的 Ref 就是手稳定伸直时的姿态。
    /// </summary>
    private async Task<Quaternion?[]?> SampleStableRelativeQuaternionsAsync()
    {
        var stableFrames = 0;
        // 阈值必须容纳 IMU 静止噪声 + yaw 慢漂（实测 1~3°/s）。
        // 原来用 1° + 连续 8 帧，噪声下永远达不到，一直耗到超时 —— 校准表现为"卡住"。
        const int requiredStable = 4;
        const double stableThresholdDeg = 5.0;
        // 每次尝试约 60ms 采样 + 20ms 间隔；40 次 ≈ 3.2 秒封顶，不会再卡死。
        const int maxAttempts = 40;

        Quaternion?[]? previous = null;

        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            var sample = await SampleRelativeQuaternionsAsync(TimeSpan.FromMilliseconds(60));
            if (sample is null)
            {
                await Task.Delay(20);
                continue;
            }

            if (previous is null)
            {
                previous = sample;
                stableFrames = 0;
                await Task.Delay(20);
                continue;
            }

            // 比较每根手指 rel 的变化；全部 < 阈值才算这一帧稳定
            var allStable = true;
            for (var finger = 0; finger < 5; finger++)
            {
                if (previous[finger] is null || sample[finger] is null)
                {
                    continue;   // 没数据的手指不参与判定
                }

                var delta = MultiplyQuat(ConjugateQuat(previous[finger]!.Value), sample[finger]!.Value);
                var w = Math.Abs(delta.W);
                var angleDeg = 2.0 * Math.Acos(Math.Clamp(w, 0.0, 1.0)) * 180.0 / Math.PI;
                if (angleDeg > stableThresholdDeg)
                {
                    allStable = false;
                    break;
                }
            }

            stableFrames = allStable ? stableFrames + 1 : 0;
            previous = sample;

            if (stableFrames >= requiredStable)
            {
                return sample;
            }

            await Task.Delay(20);
        }

        // 超时就用最后一帧，保证一定会返回、不会卡死
        return previous;
    }

    /// <summary>
    /// 直接用当前缓存的 6 路四元数算 rel —— 与运行时 UpdateImuSplay 逐帧用的是同一份数据。
    /// 归零要的就是"把当前这一帧设为零点"，用窗口平均反而引入偏差
    /// （实测静置时平均出的 Ref 与当前 rel 差 40~123°）。
    /// </summary>
    private Quaternion?[]? SampleCurrentRelativeQuaternions()
        => SampleCurrentRelativeQuaternions(out _);

    private Quaternion?[]? SampleCurrentRelativeQuaternions(out Quaternion hand)
    {
        hand = default;
        double w0, x0, y0, z0;
        var fw = new double[5];
        var fx = new double[5];
        var fy = new double[5];
        var fz = new double[5];
        var seen = new bool[6];

        lock (_quatLock)
        {
            w0 = _quatW[0]; x0 = _quatX[0]; y0 = _quatY[0]; z0 = _quatZ[0];
            seen[0] = _quatSeen[0];
            for (var i = 0; i < 5; i++)
            {
                fw[i] = _quatW[i + 1]; fx[i] = _quatX[i + 1];
                fy[i] = _quatY[i + 1]; fz[i] = _quatZ[i + 1];
                seen[i + 1] = _quatSeen[i + 1];
            }
        }

        if (!seen[0] || (w0 * w0 + x0 * x0 + y0 * y0 + z0 * z0) <= 1e-9)
        {
            return null;
        }

        var handQ = MakeQuat(w0, x0, y0, z0);
        handQ.Normalize();
        hand = handQ;

        var result = new Quaternion?[5];
        for (var i = 0; i < 5; i++)
        {
            if (!seen[i + 1] || (fw[i] * fw[i] + fx[i] * fx[i] + fy[i] * fy[i] + fz[i] * fz[i]) <= 1e-9)
            {
                continue;
            }

            var q = MakeQuat(fw[i], fx[i], fy[i], fz[i]);
            q.Normalize();
            var rel = MultiplyQuat(ConjugateQuat(handQ), q);
            rel.Normalize();
            result[i] = rel;
        }

        return result;
    }

    /// <summary>
    /// 采一小段数据并算出每根手指相对手背的四元数（平均值）。
    /// 返回长度 5 的数组，没有数据的手指是 null；连手背都没有则返回 null。
    /// </summary>
    private async Task<Quaternion?[]?> SampleRelativeQuaternionsAsync(TimeSpan window)
    {
        // 关键：必须「每帧先算 rel，再对 rel 做半球对齐平均」。
        //
        // 旧实现是分别平均 hand 和 finger，最后算 conj(hand_avg) ⊗ finger_avg。
        // 当手指相对手背的旋转接近 180°（rel.w ≈ 0）时，hand 和 finger 各自
        // 的半球符号基准会不一致，组合出来的 rel 完全错误 ——
        // 实测静置校准后 refW 与 relW 符号相反、raw 差 40~97°。
        //
        // 新实现每帧算 rel_i = conj(hand_i) ⊗ finger_i，再对 rel 累加器做
        // 半球对齐，与运行时 UpdateImuSplay 的计算顺序完全一致。
        var relW = new double[5];
        var relX = new double[5];
        var relY = new double[5];
        var relZ = new double[5];
        var relSamples = new int[5];

        var deadline = DateTime.UtcNow + window;
        while (DateTime.UtcNow < deadline)
        {
            double w0, x0, y0, z0;
            bool seen0;
            var fw = new double[5];
            var fx = new double[5];
            var fy = new double[5];
            var fz = new double[5];
            var fseen = new bool[5];

            lock (_quatLock)
            {
                w0 = _quatW[0];
                x0 = _quatX[0];
                y0 = _quatY[0];
                z0 = _quatZ[0];
                seen0 = _quatSeen[0];
                for (var finger = 0; finger < 5; finger++)
                {
                    fw[finger] = _quatW[finger + 1];
                    fx[finger] = _quatX[finger + 1];
                    fy[finger] = _quatY[finger + 1];
                    fz[finger] = _quatZ[finger + 1];
                    fseen[finger] = _quatSeen[finger + 1];
                }
            }

            if (!seen0 || w0 * w0 + x0 * x0 + y0 * y0 + z0 * z0 <= 1e-9)
            {
                await Task.Delay(20);
                continue;
            }

            var hand = MakeQuat(w0, x0, y0, z0);
            hand.Normalize();

            for (var finger = 0; finger < 5; finger++)
            {
                if (!fseen[finger] || fw[finger] * fw[finger] + fx[finger] * fx[finger]
                    + fy[finger] * fy[finger] + fz[finger] * fz[finger] <= 1e-9)
                {
                    continue;
                }

                var q = MakeQuat(fw[finger], fx[finger], fy[finger], fz[finger]);
                q.Normalize();

                // 每帧先算相对姿态
                var relative = MultiplyQuat(ConjugateQuat(hand), q);
                relative.Normalize();

                // 再对 rel 做半球对齐平均（q 与 -q 是同一旋转）
                var dot = (relW[finger] * relative.W) + (relX[finger] * relative.X)
                          + (relY[finger] * relative.Y) + (relZ[finger] * relative.Z);
                var sign = dot < 0 ? -1.0 : 1.0;
                relW[finger] += sign * relative.W;
                relX[finger] += sign * relative.X;
                relY[finger] += sign * relative.Y;
                relZ[finger] += sign * relative.Z;
                relSamples[finger]++;
            }

            await Task.Delay(20);
        }

        if (relSamples.All(count => count == 0))
        {
            return null;
        }

        var result = new Quaternion?[5];
        for (var finger = 0; finger < 5; finger++)
        {
            if (relSamples[finger] == 0)
            {
                continue;
            }

            var rel = MakeQuat(relW[finger], relX[finger], relY[finger], relZ[finger]);
            rel.Normalize();
            result[finger] = rel;
        }

        return result;
    }

    /// <summary>取四元数旋转轴（单位向量）；接近单位四元数时返回零向量。</summary>
    private static System.Windows.Media.Media3D.Vector3D QuaternionAxis(Quaternion q)
    {
        var vector = new System.Windows.Media.Media3D.Vector3D(q.X, q.Y, q.Z);
        var length = vector.Length;
        return length > 1e-6 ? vector / length : new System.Windows.Media.Media3D.Vector3D(0, 0, 0);
    }

    /// <summary>
    /// 把相对旋转投影到指定轴上的有符号弯曲角（度），同时输出横向摆动角（度）。
    ///
    /// 统一公式（所有路径共用：单向弯曲 / 校准 curl / 校准校验 / 归零校验）：
    ///   angle = 2·asin(clamp(v·n, -1, 1))
    /// 其中 (w, v) 是规范到 w≥0 的单位四元数，n 是单位弯曲轴。
    ///
    /// 为什么不用 swing-twist 的 2·atan2(proj, w)：
    ///   总角接近 180° 时 w≈0，atan2(微小投影, ≈0) 会把 8~10° 的轴倾斜放大成 90° 假弯曲。
    /// 为什么不用旧版的 total·alignment：
    ///   与 atan2 形式在混合运动下不一致，且 total·alignment 会随总角线性夸大误差。
    ///
    /// 新公式性质：
    ///   * 纯绕 n 旋转 θ 时精确等于 θ（与旧版在纯单轴旋转下一致）；
    ///   * 纯垂直于 n 的旋转 → v·n=0 → 干净地输出 0；
    ///   * 输出有界 [-180°, 180°]，w≈0 处不奇异；
    ///   * swingDeg = 总旋转角 - |弯曲角|，用于"横向摆动占主导"的门限判定。
    /// </summary>
    private static double ProjectBendDegrees(Quaternion q, Vector3D axis, out double swingDeg)
    {
        swingDeg = 0.0;
        var axisLength = axis.Length;
        if (axisLength < 1e-6)
        {
            return 0.0;
        }

        var w = q.W;
        var x = q.X;
        var y = q.Y;
        var z = q.Z;
        var norm = Math.Sqrt((w * w) + (x * x) + (y * y) + (z * z));
        if (norm < 1e-9)
        {
            return 0.0;
        }

        w /= norm;
        x /= norm;
        y /= norm;
        z /= norm;

        if (w < 0)      // q 与 -q 是同一旋转，先规范到 w≥0
        {
            w = -w;
            x = -x;
            y = -y;
            z = -z;
        }

        var vectorLength = Math.Sqrt((x * x) + (y * y) + (z * z));
        if (vectorLength < 1e-9)
        {
            return 0.0;     // 单位旋转（没有转动）
        }

        var nx = axis.X / axisLength;
        var ny = axis.Y / axisLength;
        var nz = axis.Z / axisLength;

        // 单位四元数的矢量部分 v = sin(总角/2)·旋转轴；
        // 它在弯曲轴上的分量 v·n = sin(总角/2)·cos(轴夹角)，
        // 2·asin(v·n) 即绕弯曲轴的有效弯曲角：
        //   纯绕 n 旋转 θ → v·n = sin(θ/2) → θ；
        //   纯垂直于 n     → v·n = 0       → 0；
        //   有界 [-180°,180°]、w→0 处不奇异。
        var projection = (x * nx) + (y * ny) + (z * nz);
        var bendDeg = 2.0 * Math.Asin(Math.Clamp(projection, -1.0, 1.0)) * 180.0 / Math.PI;

        var totalDeg = 2.0 * Math.Acos(Math.Clamp(w, 0.0, 1.0)) * 180.0 / Math.PI;
        swingDeg = Math.Max(0.0, totalDeg - Math.Abs(bendDeg));
        return bendDeg;
    }

    private static double SignedAngleDegrees(Quaternion q, System.Windows.Media.Media3D.Vector3D axis)
        => ProjectBendDegrees(q, axis, out _);

    /// <summary>
    /// 相对参考姿态的 curl（度）。带符号，不做绝对值 ——
    /// 手指往哪边弯取决于 IMU 的安装方向，正负不能预设，交给"张开/握拳"两点去定。
    /// </summary>
    private static double CurlDegreesFromRelative(Quaternion relative) => PitchDegrees(relative);

    /// <summary>
    /// 单向弯曲算法：只输出「绕弯曲轴的弯折」，横向摆动整体丢弃。
    ///
    /// 做法是把「手指相对参考姿态的旋转」按校准得到的弯曲轴做 swing-twist 分解：
    ///   * twist  = 绕弯曲轴的旋转 → 就是弯曲；
    ///   * swing  = 垂直于弯曲轴的旋转 → 就是左右摇晃。
    /// 只取 twist 参与弯曲量计算，swing 不产生任何输出（splay 恒为 0）。
    ///
    /// 另外加一条判定：当 swing 明显大于 twist 时，说明手指正在做横向动作
    /// （左右晃而不是弯），这时直接把弯曲量压成 0，避免横向的动作被算成弯曲。
    /// 这样即使校准轴略有偏差，也不会出现"晃手指带动弯曲"。
    /// </summary>
    private bool TryGetUnidirectionalCurl(int finger, Quaternion relative, out double angleDeg)
    {
        angleDeg = 0.0;

        var calibration = _imuCalibration;
        if (calibration is null || finger < 0 || finger >= calibration.Fingers.Count)
        {
            return false;
        }

        var entry = calibration.Fingers[finger];
        if (!entry.Valid)
        {
            return false;
        }

        var reference = MakeQuat(entry.RefW, entry.RefX, entry.RefY, entry.RefZ);
        reference.Normalize();

        var relativeToReference = MultiplyQuat(ConjugateQuat(reference), relative);

        // 没有校准轴时退回欧拉 pitch（仍然只输出弯折）
        if (!entry.HasBendAxis)
        {
            angleDeg = CurlDegreesFromRelative(relativeToReference);
            return true;
        }

        var axis = new System.Windows.Media.Media3D.Vector3D(entry.AxisX, entry.AxisY, entry.AxisZ);
        axis.Normalize();

        // 统一投影：与校准 curl / 非单向模式共用 ProjectBendDegrees，不再单独用 atan2(proj,w)
        var twistDeg = ProjectBendDegrees(relativeToReference, axis, out var swingDeg);

        // 横向摆动占主导 → 判定为"在晃手指"，不输出弯曲
        if (swingDeg > 12.0 && swingDeg > Math.Abs(twistDeg) * 1.2)
        {
            angleDeg = 0.0;
            return true;
        }

        // 返回「带符号」的角度：上层要做帧间连续性展开，
        // 不能在这里取绝对值，否则超过 180° 的累计弯曲无法还原。
        angleDeg = twistDeg;
        return true;
    }

    /// <summary>
    /// 有校准数据时，取出「绕弯曲轴的有符号角度」（度），供自适应量程归一化。
    /// 不再直接返回 0..1 的 curl —— 那需要除以 FistDeg，而 FistDeg 实测误差很大。
    /// </summary>
    private bool TryGetCalibratedCurl(int finger, Quaternion relative, out double curl, out double angleDeg)
    {
        curl = 0.0;
        angleDeg = 0.0;

        var calibration = _imuCalibration;
        if (calibration is null || finger < 0 || finger >= calibration.Fingers.Count)
        {
            return false;
        }

        var entry = calibration.Fingers[finger];
        if (!entry.Valid)
        {
            return false;
        }

        var reference = MakeQuat(entry.RefW, entry.RefX, entry.RefY, entry.RefZ);
        reference.Normalize();

        var relativeToReference = MultiplyQuat(ConjugateQuat(reference), relative);
        // 有校准轴就用「绕该轴的有符号分量」，否则退回旧的欧拉 pitch
        var degrees = entry.HasBendAxis
            ? SignedAngleDegrees(
                relativeToReference,
                new System.Windows.Media.Media3D.Vector3D(entry.AxisX, entry.AxisY, entry.AxisZ))
            : CurlDegreesFromRelative(relativeToReference);

        // 弯曲角应取绝对值：手指只能往掌心方向弯，负值同样是弯曲。
        angleDeg = Math.Abs(degrees);
        curl = angleDeg;
        return true;
    }}
