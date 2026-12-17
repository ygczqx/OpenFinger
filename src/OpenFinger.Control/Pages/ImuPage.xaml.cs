using System.Windows;
using System.Windows.Controls;

namespace OpenFinger.Control.Pages;

/// <summary>
/// IMU 页面：左侧单手 3D 预览（只吃 IMU 数据源），右侧六路姿态数值与校准。
/// 手背为参考，五指为相对手背的弯折。
/// </summary>
public partial class ImuPage : UserControl
{
    // 预览显示的左右手：默认右手，可手动切换
    private bool _previewRight = true;
    private bool _handInitialized;
    // 弯曲模式：默认单向（只弯不晃），可切到全向
    private bool _unidirectional = true;

    public ImuPage()
    {
        InitializeComponent();
        UpdateHandButtons();
        UpdateBendModeButton();
    }

    /// <summary>用户点了"开始校准"。</summary>
    public event EventHandler? CalibrationRequested;

    /// <summary>用户点了"伸直归零"（参考 SlimeVR 的 Reset）。</summary>
    public event EventHandler? ZeroRequested;

    /// <summary>用户切换了弯曲模式（单向 / 全向）。</summary>
    public event EventHandler? BendModeChanged;

    /// <summary>当前是否为单向弯曲模式。</summary>
    public bool UnidirectionalBend => _unidirectional;

    private void OnCalibrateClick(object sender, RoutedEventArgs e)
        => CalibrationRequested?.Invoke(this, EventArgs.Empty);

    private void OnZeroClick(object sender, RoutedEventArgs e)
        => ZeroRequested?.Invoke(this, EventArgs.Empty);

    private void OnBendModeClick(object sender, RoutedEventArgs e)
    {
        _unidirectional = !_unidirectional;
        UpdateBendModeButton();
        BendModeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateBendModeButton()
    {
        if (BendModeButton is null)
        {
            return;
        }

        BendModeButton.Content = _unidirectional ? "单向弯曲" : "全向活动";
        BendModeButton.ToolTip = _unidirectional
            ? "单向弯曲：只输出弯折，手指不会左右摇晃。点击切换为全向活动。"
            : "全向活动：弯折 + 左右张开。点击切换为单向弯曲。";
    }

    /// <summary>预览当前显示的是不是右手。</summary>
    public bool PreviewRight => _previewRight;

    private void OnLeftHandClick(object sender, RoutedEventArgs e) => SetPreviewHand(false);

    private void OnRightHandClick(object sender, RoutedEventArgs e) => SetPreviewHand(true);

    /// <summary>顶部按钮：点击在左手 / 右手之间来回切。</summary>
    private void OnHandSwitchClick(object sender, RoutedEventArgs e)
    {
        _handInitialized = true;
        SetPreviewHand(!_previewRight);
    }

    /// <summary>
    /// 按设备佩戴方式设定预览默认手（只在第一次生效，之后以用户手动切换为准）。
    /// </summary>
    public void SetDefaultPreviewHand(bool right)
    {
        if (_handInitialized)
        {
            return;
        }

        _handInitialized = true;
        SetPreviewHand(right);
    }

    private void SetPreviewHand(bool right)
    {
        _previewRight = right;
        UpdateHandButtons();
    }

    private void UpdateHandButtons()
    {
        if (HandSwitchButton is null)
        {
            return;
        }

        HandSwitchButton.Content = _previewRight ? "右手" : "左手";
    }

    /// <summary>
    /// 更新左侧 3D 预览。curls / splays 只来自 IMU 数据源。
    /// </summary>
    public void UpdatePreview(
        IReadOnlyList<float> curls,
        IReadOnlyList<float>? splays,
        bool hasData,
        string? hint = null)
    {
        if (HandPreview is null)
        {
            return;
        }

        if (!hasData)
        {
            HandPreview.ShowHint(hint ?? "等待 IMU 数据…");
            return;
        }

        HandPreview.UpdatePose(_previewRight, curls, splays);
    }

    /// <summary>
    /// 更新「手柄姿态」卡片。由主窗口周期调用（OpenVR 读数）。
    /// 任意一侧无数据时对应行显示 "-"。
    /// </summary>
    public void UpdateVrController(
        string status,
        (bool Valid, float X, float Y, float Z, float Qw, float Qx, float Qy, float Qz, string State) left,
        (bool Valid, float X, float Y, float Z, float Qw, float Qx, float Qy, float Qz, string State) right)
    {
        if (VrStatusText is null)
        {
            return;
        }

        VrStatusText.Text = status;

        ApplyVrRow(left, VrLeftPosXText, VrLeftPosYText, VrLeftPosZText,
                   VrLeftStateText, VrLeftQuatText, VrLeftEulerText);
        ApplyVrRow(right, VrRightPosXText, VrRightPosYText, VrRightPosZText,
                   VrRightStateText, VrRightQuatText, VrRightEulerText);
    }

    private static void ApplyVrRow(
        (bool Valid, float X, float Y, float Z, float Qw, float Qx, float Qy, float Qz, string State) pose,
        System.Windows.Controls.TextBlock posX,
        System.Windows.Controls.TextBlock posY,
        System.Windows.Controls.TextBlock posZ,
        System.Windows.Controls.TextBlock state,
        System.Windows.Controls.TextBlock quat,
        System.Windows.Controls.TextBlock euler)
    {
        if (posX is null || posY is null || posZ is null || state is null || quat is null || euler is null)
        {
            return;
        }

        if (!pose.Valid)
        {
            posX.Text = "-";
            posY.Text = "-";
            posZ.Text = "-";
            state.Text = string.IsNullOrEmpty(pose.State) ? "无数据" : pose.State;
            quat.Text = "-";
            euler.Text = "-";
            return;
        }

        posX.Text = $"{pose.X,7:F3}";
        posY.Text = $"{pose.Y,7:F3}";
        posZ.Text = $"{pose.Z,7:F3}";
        state.Text = pose.State;
        quat.Text = $"({pose.Qw:0.0000}, {pose.Qx:0.0000}, {pose.Qy:0.0000}, {pose.Qz:0.0000})";

        // 四元数转欧拉角（度），便于直观判断朝向。
        // 用固定宽度 + 右对齐，让两行（左手/右手）的数字纵向对齐。
        var q = new System.Windows.Media.Media3D.Quaternion(pose.Qx, pose.Qy, pose.Qz, pose.Qw);
        q.Normalize();
        var (roll, pitch, yaw) = ToEuler(q);
        euler.Text = $"R {roll,7:0.0}°    P {pitch,7:0.0}°    Y {yaw,7:0.0}°";
    }

    /// <summary>
    /// 更新「弯曲诊断」表格：每根手指的 raw 角度、curl、range。
    /// 参数顺序都是五根手指：拇指、食指、中指、无名指、小指。
    /// </summary>
    public void UpdateCurlDiagnostics(
        IReadOnlyList<double>? rawDegrees,
        IReadOnlyList<double>? curl,
        IReadOnlyList<double>? rangeDegrees)
    {
        if (ThumbRawText is null)
        {
            return;
        }

        var rawTexts = new[] { ThumbRawText, IndexRawText, MiddleRawText, RingRawText, PinkyRawText };
        var curlTexts = new[] { ThumbCurlText, IndexCurlText, MiddleCurlText, RingCurlText, PinkyCurlText };
        var rangeTexts = new[] { ThumbRangeText, IndexRangeText, MiddleRangeText, RingRangeText, PinkyRangeText };

        for (var i = 0; i < 5; i++)
        {
            rawTexts[i].Text = rawDegrees is not null && i < rawDegrees.Count
                ? $"{rawDegrees[i]:0.0}"
                : "-";
            curlTexts[i].Text = curl is not null && i < curl.Count
                ? $"{curl[i]:0.00}"
                : "-";
            rangeTexts[i].Text = rangeDegrees is not null && i < rangeDegrees.Count && rangeDegrees[i] > 0
                ? $"{rangeDegrees[i]:0.0}"
                : "-";
        }
    }

    /// <summary>
    /// 更新「指尖位置」表格：X/Y/Z（厘米）+ 指根到指尖的直线距离。
    /// 位置由 FingerKinematics 用骨长 + 弯曲角正推得到（不是加速度积分）。
    /// </summary>
    public void UpdateFingertipPositions(
        IReadOnlyList<Preview.FingerKinematics.FingerResult>? tips)
    {
        if (ThumbTipXText is null)
        {
            return;
        }

        var xTexts = new[] { ThumbTipXText, IndexTipXText, MiddleTipXText, RingTipXText, PinkyTipXText };
        var yTexts = new[] { ThumbTipYText, IndexTipYText, MiddleTipYText, RingTipYText, PinkyTipYText };
        var zTexts = new[] { ThumbTipZText, IndexTipZText, MiddleTipZText, RingTipZText, PinkyTipZText };
        var lenTexts = new[] { ThumbTipLenText, IndexTipLenText, MiddleTipLenText, RingTipLenText, PinkyTipLenText };

        for (var i = 0; i < 5; i++)
        {
            if (tips is not null && i < tips.Count)
            {
                var r = tips[i];
                // 米 → 厘米
                xTexts[i].Text = $"{r.Tip.X * 100.0,7:F1}";
                yTexts[i].Text = $"{r.Tip.Y * 100.0,7:F1}";
                zTexts[i].Text = $"{r.Tip.Z * 100.0,7:F1}";
                lenTexts[i].Text = $"{r.StraightLineDist * 100.0:F1} cm";
            }
            else
            {
                xTexts[i].Text = "-";
                yTexts[i].Text = "-";
                zTexts[i].Text = "-";
                lenTexts[i].Text = "-";
            }
        }
    }

    /// <summary>校准过程中更新按钮状态与提示文字（step 传 null 表示隐藏步骤提示）。</summary>
    public void SetCalibrationState(bool busy, string? summary, string? step)
    {
        if (ImuCalibrateButton is not null)
        {
            ImuCalibrateButton.IsEnabled = !busy;
            ImuCalibrateButton.Content = busy ? "校准中…" : "开始校准";
        }

        if (ImuZeroButton is not null)
        {
            ImuZeroButton.IsEnabled = !busy;
        }

        if (CalibrationSummaryText is not null && summary is not null)
        {
            CalibrationSummaryText.Text = summary;
        }

        if (CalibrationStepText is not null)
        {
            CalibrationStepText.Text = step ?? string.Empty;
            CalibrationStepText.Visibility = string.IsNullOrWhiteSpace(step) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <summary>由主窗口周期调用：6 路四元数 + 是否收到 + 数据年龄（秒）。</summary>
    public void UpdatePoses(
        double[] w, double[] x, double[] y, double[] z,
        bool[] seen, double[] ageSeconds,
        int sensorCount = -1, double frameAgeSeconds = double.MaxValue)
    {
        if (QuatStatusText is null)
        {
            return;
        }

        var any = false;

        for (var i = 0; i < 6; i++)
        {
            var fresh = seen[i] && ageSeconds[i] <= 2.0;
            any |= fresh;

            if (!fresh)
            {
                SetRow(i, "-", "-", "-");
                SetQuatRow(i, "-");
                continue;
            }

            var lengthSquared = w[i] * w[i] + x[i] * x[i] + y[i] * y[i] + z[i] * z[i];
            if (lengthSquared < 1e-9)
            {
                SetQuatRow(i, "(无数据)");
                continue;
            }

            // WPF 构造是 (x,y,z,w)，外部数据是 (w,x,y,z)
            var q = new System.Windows.Media.Media3D.Quaternion(x[i], y[i], z[i], w[i]);
            q.Normalize();
            var (roll, pitch, yaw) = ToEuler(q);
            SetRow(i, $"{roll:0.0}°", $"{pitch:0.0}°", $"{yaw:0.0}°");

            // 每颗 IMU 都显示自己的四元数。(1,0,0,0) = 单位四元数 = 没有旋转，
            // 通常是上电初值或该通道还没真正开始融合。
            var isIdentity = Math.Abs(w[i] - 1.0) < 1e-4
                             && Math.Abs(x[i]) < 1e-4
                             && Math.Abs(y[i]) < 1e-4
                             && Math.Abs(z[i]) < 1e-4;
            SetQuatRow(i, $"({q.W:0.0000}, {q.X:0.0000}, {q.Y:0.0000}, {q.Z:0.0000})"
                          + (isIdentity ? "  未开始融合" : string.Empty));
        }

        if (any)
        {
            QuatStatusText.Text = $"数据正常（{sensorCount} 颗在线，{ageSeconds[0]:0.00} s 前更新）";
            return;
        }

        if (frameAgeSeconds <= 2.0)
        {
            QuatStatusText.Text = sensorCount == 0
                ? "固件在线，但上报 0 颗 IMU：引脚未接 / 未供电 / 未在刷写页启用"
                : $"固件在线，上报 {sensorCount} 颗，但还没收到姿态数据";
            return;
        }

        QuatStatusText.Text = "没有收到任何 IMU 数据（检查固件是否为 IMU 版本、Wi-Fi 是否连上）";
    }

    private void SetRow(int index, string roll, string pitch, string yaw)
    {
        var texts = index switch
        {
            0 => (HandRollText, HandPitchText, HandYawText),
            1 => (ThumbRollText, ThumbPitchText, ThumbYawText),
            2 => (IndexRollText, IndexPitchText, IndexYawText),
            3 => (MiddleRollText, MiddlePitchText, MiddleYawText),
            4 => (RingRollText, RingPitchText, RingYawText),
            _ => (PinkyRollText, PinkyPitchText, PinkyYawText),
        };

        if (texts.Item1 is null)
        {
            return;
        }

        texts.Item1.Text = roll;
        texts.Item2.Text = pitch;
        texts.Item3.Text = yaw;
    }

    private void SetQuatRow(int index, string text)
    {
        var target = index switch
        {
            0 => HandQuatText,
            1 => ThumbQuatText,
            2 => IndexQuatText,
            3 => MiddleQuatText,
            4 => RingQuatText,
            _ => PinkyQuatText,
        };

        if (target is not null)
        {
            target.Text = text;
        }
    }

    private static (double Roll, double Pitch, double Yaw) ToEuler(System.Windows.Media.Media3D.Quaternion q)
    {
        var roll = Math.Atan2(2 * (q.W * q.X + q.Y * q.Z), 1 - 2 * (q.X * q.X + q.Y * q.Y));
        var sinP = Math.Clamp(2 * (q.W * q.Y - q.Z * q.X), -1, 1);
        var pitch = Math.Asin(sinP);
        var yaw = Math.Atan2(2 * (q.W * q.Z + q.X * q.Y), 1 - 2 * (q.Y * q.Y + q.Z * q.Z));
        const double rad2deg = 180.0 / Math.PI;
        return (roll * rad2deg, pitch * rad2deg, yaw * rad2deg);
    }
}
