using System.Windows;
using System.Windows.Controls;

namespace OpenFinger.Control.Pages;

/// <summary>
/// IMU 页面：只显示六路姿态的角度数值（3D 预览已移除）。
/// 手背为参考，五指为相对手背的弯折。
/// </summary>
public partial class ImuPage : UserControl
{
    public ImuPage()
    {
        InitializeComponent();
    }

    /// <summary>用户点了"开始校准"。</summary>
    public event EventHandler? CalibrationRequested;

    private void OnCalibrateClick(object sender, RoutedEventArgs e)
        => CalibrationRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>校准过程中更新按钮状态与提示文字（step 传 null 表示隐藏步骤提示）。</summary>
    public void SetCalibrationState(bool busy, string? summary, string? step)
    {
        if (ImuCalibrateButton is null)
        {
            return;
        }

        ImuCalibrateButton.IsEnabled = !busy;
        ImuCalibrateButton.Content = busy ? "校准中…" : "开始校准";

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
                continue;
            }

            var lengthSquared = w[i] * w[i] + x[i] * x[i] + y[i] * y[i] + z[i] * z[i];
            if (lengthSquared < 1e-9)
            {
                continue;
            }

            var q = new System.Windows.Media.Media3D.Quaternion(w[i], x[i], y[i], z[i]);
            q.Normalize();
            var (roll, pitch, yaw) = ToEuler(q);
            SetRow(i, $"{roll:0.0}°", $"{pitch:0.0}°", $"{yaw:0.0}°");

            if (i == 0 && QuatText is not null)
            {
                QuatText.Text = $"q = ({q.W:0.0000}, {q.X:0.0000}, {q.Y:0.0000}, {q.Z:0.0000})";
            }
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
