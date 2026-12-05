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

            // 关键：直接用「当前缓存的 6 路四元数」算 rel 存 Ref，
            // 与运行时 UpdateImuSplay 用的是同一份 _quatW[]，保证零点和运行完全同源。
            // 之前的采样函数做窗口平均，静置时也会引入偏差（实测 rawAfterStore 40~123°）。
            var sample = SampleCurrentRelativeQuaternions();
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
                entry.RefW = q.W;
                entry.RefX = q.X;
                entry.RefY = q.Y;
                entry.RefZ = q.Z;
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
            var verify = SampleCurrentRelativeQuaternions();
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
        UpdateImuCalibrationSummary();
    }

    private static int ValidFingerCount(ImuHandCalibration? calibration)
        => calibration?.Fingers.Count(f => f.Valid) ?? 0;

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
                      + $"张开 {valid.Average(f => f.OpenDeg):F0}° / 握拳 {valid.Average(f => f.FistDeg):F0}°"
                      + (splayFingers > 0 ? $" / 张开轴 {splayFingers} 根" : " / 张开轴未校准")
                      + "。";

        // 每根手指的具体角度，方便判断哪根装反了/幅度太小
        var perFinger = new List<string>();
        for (var finger = 0; finger < _imuCalibration.Fingers.Count && finger < ImuFingerNames.Length; finger++)
        {
            var item = _imuCalibration.Fingers[finger];
            if (!item.Valid)
            {
                continue;
            }

            perFinger.Add($"{ImuFingerNames[finger]} {item.OpenDeg:F0}°→{item.FistDeg:F0}°"
                          + (item.HasSplayAxis ? $"/{item.SplayDeg:F0}°" : "/-"));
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
                ("① 手指向前伸直", "五指并拢、手指向前伸直，手腕自然平放"),
                ("② 握拳", "用力握拳到底，保持住"),
                ("③ 五指张开", "五指尽量向两侧分开，手掌保持平"),
            };

            var captured = new List<Quaternion?[]>();
            for (var step = 0; step < steps.Length; step++)
            {
                for (var remain = 3; remain >= 1; remain--)
                {
                    page.SetCalibrationState(
                        true,
                        null,
                        $"{steps[step].Title}：{steps[step].Detail} — {remain} 秒");
                    await Task.Delay(1000);
                }

                // 倒计时结束后进入采样，可能要 1~3 秒（等手稳定 / 取峰值）。
                // 必须更新提示，否则界面一直停在"1 秒"，看起来像卡死。
                page.SetCalibrationState(
                    true,
                    null,
                    $"{steps[step].Title}：正在采样，请保持姿势不动…");

                // 伸直步直接用当前帧（与运行时同源，保证零点准确）；
                // 握拳/张开步取峰值，对动作时机更宽容。
                var sample = step == 0
                    ? SampleCurrentRelativeQuaternions()
                    : await SamplePeakRelativeQuaternionsAsync(captured[0], TimeSpan.FromMilliseconds(120), 10);
                if (sample is null)
                {
                    page.SetCalibrationState(
                        false,
                        "校准失败：没有收到手背 IMU（通道 0）的数据。确认手套在线后重试。",
                        null);
                    return;
                }

                captured.Add(sample);
            }

            // 三个姿态都有数据的手指才校准；其余标记为不参与
            var validFingers = new bool[5];
            for (var finger = 0; finger < 5; finger++)
            {
                validFingers[finger] = captured[0][finger] is not null
                                       && captured[1][finger] is not null
                                       && captured[2][finger] is not null;
            }

            if (!validFingers.Any(flag => flag))
            {
                page.SetCalibrationState(
                    false,
                    "校准失败：只收到手背 IMU，没有任何手指通道的数据。检查 IMU 通道配置后重试。",
                    null);
                return;
            }

            var side = ResolveImuHandSide();
            var calibration = new ImuHandCalibration { Side = side, CalibratedUtc = DateTime.UtcNow };
            var weak = new List<string>();

            for (var finger = 0; finger < 5; finger++)
            {
                if (!validFingers[finger])
                {
                    calibration.Fingers.Add(new ImuFingerCalibration { Valid = false });
                    continue;
                }

                var reference = captured[0][finger]!.Value;
                // 伸直姿态就是 0 点，握拳姿态是 1 点，五指张开姿态对应 splay 1
                var fist = MultiplyQuat(ConjugateQuat(reference), captured[1][finger]!.Value);
                var spread = MultiplyQuat(ConjugateQuat(reference), captured[2][finger]!.Value);

                // 把「伸直→握拳」这次旋转的轴当作该手指的弯曲轴，
                // 以后运行时只取绕这个轴的分量。
                var bendAxis = QuaternionAxis(fist);
                var openDeg = 0.0;
                var fistDeg = bendAxis.Length > 1e-6
                    ? SignedAngleDegrees(fist, bendAxis)
                    : CurlDegreesFromRelative(fist);

                // 张开轴同理；角度太小说明没张开，宁可不存（运行时退回旧算法）
                var splayAxis = QuaternionAxis(spread);
                var splayDeg = splayAxis.Length > 1e-6
                    ? Math.Abs(SignedAngleDegrees(spread, splayAxis))
                    : 0.0;
                if (splayDeg < 8.0 || splayDeg > 120.0)
                {
                    splayAxis = new System.Windows.Media.Media3D.Vector3D(0, 0, 0);
                    splayDeg = 0.0;
                }

                // 伸直→握拳的角度必须落在物理上说得通的范围。
                // 手指从伸直到握拳一般 40°~150°；IMU 装在指中时累计 MCP+PIP，
                // 单帧四元数最多能表示到 180°，所以上界放到 180° ——
                // 原来卡在 150° 会把指中安装的手指全部判成无效（实测五根全兜底 60°）。
                if (fistDeg < 20.0 || fistDeg > 180.0)
                {
                    weak.Add($"{ImuFingerNames[finger]}（{openDeg:F0}°→{fistDeg:F0}°）");
                    fistDeg = 60.0;
                }

                calibration.Fingers.Add(new ImuFingerCalibration
                {
                    Valid = true,
                    RefW = reference.W,
                    RefX = reference.X,
                    RefY = reference.Y,
                    RefZ = reference.Z,
                    AxisX = bendAxis.X,
                    AxisY = bendAxis.Y,
                    AxisZ = bendAxis.Z,
                    SplayAxisX = splayAxis.X,
                    SplayAxisY = splayAxis.Y,
                    SplayAxisZ = splayAxis.Z,
                    SplayDeg = splayDeg,
                    OpenDeg = openDeg,
                    FistDeg = fistDeg,
                });
            }

            ImuCalibrationStore.Save(calibration);
            _imuCalibration = calibration;
            _imuCalibrationLoaded = true;
            UpdateImuCalibrationSummary();

            // 校准完成后清掉所有弯曲运行状态（展开 + 自适应量程 + 基线），
            // 否则校准期间握拳积累的量程/展开值会让校准完的伸直手指显示成弯曲。
            ResetImuCurlRuntime();

            var valid = calibration.Fingers.Where(f => f.Valid).ToList();
            var summary = $"已校准（{(side == "left" ? "左手" : "右手")}，{valid.Count} 根手指："
                          + $"{DescribeValidFingers(calibration)}）"
                          + $" {calibration.CalibratedUtc.ToLocalTime():MM-dd HH:mm}："
                          + $"张开 {valid.Average(f => f.OpenDeg):F0}° / "
                          + $"握拳 {valid.Average(f => f.FistDeg):F0}°。";

            if (valid.Count < 5)
            {
                summary += " 其余手指没有数据，继续用自动基线。";
            }

            if (weak.Count > 0)
            {
                summary += $" 幅度偏小的手指：{string.Join("、", weak)}（已按 60° 兜底）。";
            }

            page.SetCalibrationState(false, summary, null);
        }
        finally
        {
            _imuCalibrationRunning = false;
        }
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
    {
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

        var hand = MakeQuat(w0, x0, y0, z0);
        hand.Normalize();

        var result = new Quaternion?[5];
        for (var i = 0; i < 5; i++)
        {
            if (!seen[i + 1] || (fw[i] * fw[i] + fx[i] * fx[i] + fy[i] * fy[i] + fz[i] * fz[i]) <= 1e-9)
            {
                continue;
            }

            var q = MakeQuat(fw[i], fx[i], fy[i], fz[i]);
            q.Normalize();
            var rel = MultiplyQuat(ConjugateQuat(hand), q);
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
    /// 相对旋转绕指定轴的有符号角度（度）。
    ///
    /// 采用「总旋转角 × 对齐度」而不是经典的 swing-twist 投影 2·atan2(proj, w)：
    ///
    ///   angle = 2·acos(|w|) × (旋转轴 · 弯曲轴)
    ///
    /// 为什么必须换：手掌左右偏转时，rel 里混进一个「绕其他轴的大旋转」。
    /// 经典公式的分母 w = cos(总角/2)，总角接近 180° 时 w≈0，
    /// atan2(微小投影, ≈0) 会把 8~10° 的弯曲轴倾斜放大成 90° 的假弯曲
    /// —— 实测就是「手掌左转影响食指中指、右转影响无名指小指」。
    ///
    /// 新公式天然有界：|angle| ≤ 总旋转角 ≤ 180°，
    /// 且旋转与弯曲轴垂直时对齐度=0，会干净地输出 0。
    /// </summary>
    private static double SignedAngleDegrees(Quaternion q, System.Windows.Media.Media3D.Vector3D axis)
    {
        var axisLength = axis.Length;
        if (axisLength < 1e-6)
        {
            return 0.0;
        }

        var w = q.W;
        var x = q.X;
        var y = q.Y;
        var z = q.Z;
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

        w = Math.Clamp(w, 0.0, 1.0);
        var totalDeg = 2.0 * Math.Acos(w) * 180.0 / Math.PI;   // 总旋转角，0..180

        var nx = axis.X / axisLength;
        var ny = axis.Y / axisLength;
        var nz = axis.Z / axisLength;

        // 旋转轴与弯曲轴的对齐度（-1..1）；为 0 表示这次旋转完全不在弯曲轴上
        var alignment = ((x * nx) + (y * ny) + (z * nz)) / vectorLength;

        return totalDeg * alignment;
    }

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

        var w = relativeToReference.W;
        var vx = relativeToReference.X;
        var vy = relativeToReference.Y;
        var vz = relativeToReference.Z;
        if (w < 0)
        {
            // q 与 -q 是同一旋转，先规范到 w>=0，否则角度会算成 360-θ
            w = -w;
            vx = -vx;
            vy = -vy;
            vz = -vz;
        }

        // twist：矢量部分在弯曲轴上的投影
        var projection = (vx * axis.X) + (vy * axis.Y) + (vz * axis.Z);
        var twistDeg = 2.0 * Math.Atan2(projection, w) * 180.0 / Math.PI;

        // swing：去掉 twist 之后剩下的矢量长度（垂直于弯曲轴的分量）
        var totalSquared = (vx * vx) + (vy * vy) + (vz * vz);
        var swingLen = Math.Sqrt(Math.Max(0.0, totalSquared - (projection * projection)));
        var swingDeg = 2.0 * Math.Atan2(swingLen, w) * 180.0 / Math.PI;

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
