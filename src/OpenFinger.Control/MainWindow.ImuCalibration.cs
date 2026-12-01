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

                var sample = SampleRelativeQuaternions(TimeSpan.FromMilliseconds(350));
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

                // 伸直→握拳的角度必须落在物理上说得通的范围：
                // 手指从伸直到握拳一般 40°~150°。太小说明没采到动作，
                // 超过 150° 基本是采样时手腕动了或轴选歪了，
                // 这两种情况都按 60° 兜底，否则运行时弯曲量会被压扁或一直饱和。
                if (fistDeg < 20.0 || fistDeg > 150.0)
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
    /// 采一小段数据并算出每根手指相对手背的四元数（平均值）。
    /// 返回长度 5 的数组，没有数据的手指是 null；连手背都没有则返回 null。
    /// </summary>
    private Quaternion?[]? SampleRelativeQuaternions(TimeSpan window)
    {
        var handW = 0.0;
        var handX = 0.0;
        var handY = 0.0;
        var handZ = 0.0;
        var fingerW = new double[5];
        var fingerX = new double[5];
        var fingerY = new double[5];
        var fingerZ = new double[5];
        var handSamples = 0;
        var fingerSamples = new int[5];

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

            if (seen0 && w0 * w0 + x0 * x0 + y0 * y0 + z0 * z0 > 1e-9)
            {
                // 半球对齐，避免 w 符号相反的点相互抵消
                var sign = handW * w0 + handX * x0 + handY * y0 + handZ * z0 < 0 ? -1.0 : 1.0;
                handW += sign * w0;
                handX += sign * x0;
                handY += sign * y0;
                handZ += sign * z0;
                handSamples++;
            }

            for (var finger = 0; finger < 5; finger++)
            {
                if (!fseen[finger] || fw[finger] * fw[finger] + fx[finger] * fx[finger]
                    + fy[finger] * fy[finger] + fz[finger] * fz[finger] <= 1e-9)
                {
                    continue;
                }

                var sign = fingerW[finger] * fw[finger] + fingerX[finger] * fx[finger]
                           + fingerY[finger] * fy[finger] + fingerZ[finger] * fz[finger] < 0 ? -1.0 : 1.0;
                fingerW[finger] += sign * fw[finger];
                fingerX[finger] += sign * fx[finger];
                fingerY[finger] += sign * fy[finger];
                fingerZ[finger] += sign * fz[finger];
                fingerSamples[finger]++;
            }

            Thread.Sleep(20);
        }

        if (handSamples == 0)
        {
            return null;
        }

        var hand = new Quaternion(handW, handX, handY, handZ);
        hand.Normalize();

        var result = new Quaternion?[5];
        for (var finger = 0; finger < 5; finger++)
        {
            if (fingerSamples[finger] == 0)
            {
                continue;
            }

            var q = new Quaternion(fingerW[finger], fingerX[finger], fingerY[finger], fingerZ[finger]);
            q.Normalize();
            // 与运行时保持一致：rel = conj(hand) ⊗ finger（手背坐标系为基准）
            var relative = MultiplyQuat(ConjugateQuat(hand), q);
            relative.Normalize();
            result[finger] = relative;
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
    /// 相对旋转绕指定轴的有符号角度（度）。等价于 swing-twist 分解里的 twist 分量：
    /// q 的矢量部分在轴上的投影是 sin(θ/2)，所以 θ = 2·atan2(proj, w)。
    ///
    /// 注意：四元数 q 和 -q 表示同一个旋转。若不先把 w 规范到非负，
    /// w<0 时 atan2 会给出 360°-θ，实测里就出现过 222°、186° 这种假角度，
    /// 校准得到的握拳量被放大，运行时弯曲量被压缩甚至饱和。
    /// </summary>
    private static double SignedAngleDegrees(Quaternion q, System.Windows.Media.Media3D.Vector3D axis)
    {
        var length = axis.Length;
        if (length < 1e-6)
        {
            return 0.0;
        }

        var w = q.W;
        var x = q.X;
        var y = q.Y;
        var z = q.Z;
        if (w < 0)
        {
            w = -w;
            x = -x;
            y = -y;
            z = -z;
        }

        var normalized = axis / length;
        var vector = new System.Windows.Media.Media3D.Vector3D(x, y, z);
        var projection = System.Windows.Media.Media3D.Vector3D.DotProduct(vector, normalized);
        return 2.0 * Math.Atan2(projection, w) * 180.0 / Math.PI;
    }

    /// <summary>
    /// 相对参考姿态的 curl（度）。带符号，不做绝对值 ——
    /// 手指往哪边弯取决于 IMU 的安装方向，正负不能预设，交给"张开/握拳"两点去定。
    /// </summary>
    private static double CurlDegreesFromRelative(Quaternion relative) => PitchDegrees(relative);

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

        var reference = new Quaternion(entry.RefW, entry.RefX, entry.RefY, entry.RefZ);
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
