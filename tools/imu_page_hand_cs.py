from pathlib import Path

CTL = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control"

(CTL / "Pages" / "ImuPage.xaml.cs").write_text('''using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Color = System.Windows.Media.Color;

namespace OpenFinger.Control.Pages;

/// <summary>
/// IMU 页面：用手形示意图显示 6 颗 BMI160（手背 + 五指）。
/// 每个点里的指针表示该 IMU 当前的倾斜方向，颜色表示倾斜幅度。
/// </summary>
public partial class ImuPage : UserControl
{
    private static readonly (string Name, double X, double Y)[] DotLayout =
    {
        ("手背", 150, 235),
        ("拇指", 52, 196),
        ("食指", 106, 96),
        ("中指", 142, 74),
        ("无名指", 178, 88),
        ("小指", 214, 116),
    };

    private readonly Ellipse[] _dots = new Ellipse[6];
    private readonly Line[] _needles = new Line[6];
    private bool _handBuilt;

    public ImuPage()
    {
        InitializeComponent();
        Loaded += (_, _) => EnsureHandBuilt();
    }

    /// <summary>由主窗口周期调用：6 路四元数 + 是否收到 + 数据年龄（秒）。</summary>
    public void UpdatePoses(
        double[] w, double[] x, double[] y, double[] z,
        bool[] seen, double[] ageSeconds)
    {
        if (QuatStatusText is null)
        {
            return;
        }

        EnsureHandBuilt();

        var any = false;
        for (var i = 0; i < 6; i++)
        {
            var fresh = seen[i] && ageSeconds[i] <= 2.0;
            any |= fresh;

            if (!fresh)
            {
                SetRow(i, "-", "-", "-");
                if (_dots[i] is not null)
                {
                    _dots[i].Opacity = 0.25;
                    _needles[i].Opacity = 0.15;
                }
                continue;
            }

            var q = new Quaternion(w[i], x[i], y[i], z[i]);
            if (w[i] * w[i] + x[i] * x[i] + y[i] * y[i] + z[i] * z[i] < 1e-9)
            {
                continue;
            }

            q.Normalize();
            var (roll, pitch, yaw) = ToEuler(q);
            SetRow(i, $"{roll:0.0}°", $"{pitch:0.0}°", $"{yaw:0.0}°");
            UpdateDot(i, roll, pitch);

            if (i == 0)
            {
                QuatText.Text = $"q = ({q.W:0.0000}, {q.X:0.0000}, {q.Y:0.0000}, {q.Z:0.0000})";
            }
        }

        QuatStatusText.Text = any
            ? $"数据正常（{ageSeconds[0]:0.00} s 前更新）"
            : "没有收到姿态数据（需 IMU 固件 0.1.0 及以上）";
    }

    private void UpdateDot(int index, double roll, double pitch)
    {
        if (_dots[index] is null)
        {
            return;
        }

        // 倾斜幅度决定颜色与指针长度
        var tilt = Math.Min(1.0, Math.Sqrt(roll * roll + pitch * pitch) / 60.0);
        var color = Color.FromRgb(
            (byte)(0x4C + (0xE0 - 0x4C) * tilt),
            (byte)(0x8B - 0x40 * tilt),
            (byte)(0xD8 - 0x90 * tilt));

        _dots[index].Opacity = 1.0;
        _dots[index].Fill = new SolidColorBrush(color);
        _needles[index].Opacity = 1.0;

        // 指针方向：roll 控制左右，pitch 控制上下
        var dx = Math.Sin(roll * Math.PI / 180.0);
        var dy = -Math.Sin(pitch * Math.PI / 180.0);
        var len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-6)
        {
            dx = 0; dy = -1; len = 1;
        }

        const double radius = 11;
        _needles[index].X1 = DotLayout[index].X;
        _needles[index].Y1 = DotLayout[index].Y;
        _needles[index].X2 = DotLayout[index].X + dx / len * radius;
        _needles[index].Y2 = DotLayout[index].Y + dy / len * radius;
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

    private static (double Roll, double Pitch, double Yaw) ToEuler(Quaternion q)
    {
        var roll = Math.Atan2(2 * (q.W * q.X + q.Y * q.Z), 1 - 2 * (q.X * q.X + q.Y * q.Y));
        var sinP = Math.Clamp(2 * (q.W * q.Y - q.Z * q.X), -1, 1);
        var pitch = Math.Asin(sinP);
        var yaw = Math.Atan2(2 * (q.W * q.Z + q.X * q.Y), 1 - 2 * (q.Y * q.Y + q.Z * q.Z));
        const double rad2deg = 180.0 / Math.PI;
        return (roll * rad2deg, pitch * rad2deg, yaw * rad2deg);
    }

    // ---------------- 手形示意图 ----------------
    private void EnsureHandBuilt()
    {
        if (_handBuilt || HandCanvas is null)
        {
            return;
        }

        _handBuilt = true;

        var outline = new SolidColorBrush(Color.FromRgb(0x2F, 0x3E, 0x52));
        var outlineStroke = new SolidColorBrush(Color.FromRgb(0x50, 0x64, 0x80));

        // 手掌
        AddPart(112, 214, 76, 96, 18, outline, outlineStroke);
        // 五指（从拇指到小指）
        AddRotatedPart(46, 196, 26, 62, 20, -52, outline, outlineStroke);   // 拇指
        AddPart(94, 92, 24, 118, 12, outline, outlineStroke);               // 食指
        AddPart(130, 70, 24, 140, 12, outline, outlineStroke);              // 中指
        AddPart(166, 84, 23, 126, 12, outline, outlineStroke);              // 无名指
        AddPart(200, 110, 21, 100, 11, outline, outlineStroke);             // 小指

        for (var i = 0; i < DotLayout.Length; i++)
        {
            var (name, cx, cy) = DotLayout[i];

            var halo = new Ellipse
            {
                Width = 34,
                Height = 34,
                Fill = Brushes.Transparent,
                Stroke = new SolidColorBrush(Color.FromRgb(0x4C, 0x8B, 0xD8)),
                StrokeThickness = 1,
                Opacity = 0.35,
            };
            Canvas.SetLeft(halo, cx - 17);
            Canvas.SetTop(halo, cy - 17);
            HandCanvas.Children.Add(halo);

            var dot = new Ellipse
            {
                Width = 22,
                Height = 22,
                Fill = new SolidColorBrush(Color.FromRgb(0x4C, 0x8B, 0xD8)),
                Stroke = new SolidColorBrush(Color.FromRgb(0xE6, 0xF0, 0xFA)),
                StrokeThickness = 1.5,
                Opacity = 0.25,
            };
            Canvas.SetLeft(dot, cx - 11);
            Canvas.SetTop(dot, cy - 11);
            HandCanvas.Children.Add(dot);
            _dots[i] = dot;

            var needle = new Line
            {
                X1 = cx,
                Y1 = cy,
                X2 = cx,
                Y2 = cy - 11,
                Stroke = new SolidColorBrush(Color.FromRgb(0x10, 0x18, 0x22)),
                StrokeThickness = 2,
                Opacity = 0.15,
            };
            HandCanvas.Children.Add(needle);
            _needles[i] = needle;

            var label = new TextBlock
            {
                Text = name,
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(0x8E, 0x9C, 0xAE)),
            };
            Canvas.SetLeft(label, cx - 12);
            Canvas.SetTop(label, cy + 14);
            HandCanvas.Children.Add(label);
        }
    }

    private void AddPart(double left, double top, double width, double height, double radius, Brush fill, Brush stroke)
    {
        var rect = new Rectangle
        {
            Width = width,
            Height = height,
            RadiusX = radius,
            RadiusY = radius,
            Fill = fill,
            Stroke = stroke,
            StrokeThickness = 1,
            Opacity = 0.55,
        };
        Canvas.SetLeft(rect, left);
        Canvas.SetTop(rect, top);
        HandCanvas.Children.Add(rect);
    }

    private void AddRotatedPart(double left, double top, double width, double height, double radius, double angle, Brush fill, Brush stroke)
    {
        var rect = new Rectangle
        {
            Width = width,
            Height = height,
            RadiusX = radius,
            RadiusY = radius,
            Fill = fill,
            Stroke = stroke,
            StrokeThickness = 1,
            Opacity = 0.55,
            RenderTransform = new RotateTransform(angle, width / 2, height / 2),
        };
        Canvas.SetLeft(rect, left);
        Canvas.SetTop(rect, top);
        HandCanvas.Children.Add(rect);
    }
}
''', encoding="utf-8")
print("rewritten: ImuPage.xaml.cs（手形 + 6 个点）")
