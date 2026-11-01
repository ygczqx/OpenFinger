using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Color = System.Windows.Media.Color;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace OpenFinger.Control.Pages;

/// <summary>
/// IMU 页面：3D 手部骨架 + 6 个 IMU 标记。
/// 手背 IMU 决定整只手的朝向；每根手指的弯曲由「手背四元数⁻¹ × 手指四元数」的 pitch（curl）决定。
/// </summary>
public partial class ImuPage : UserControl
{
    private const int FingerCount = 5;

    // 各手指的根部位置与三段长度（单位：米，手背坐标系 X 右 / Y 前 / Z 上）
    private static readonly double[] KnuckleX = { -0.032, -0.011, 0.011, 0.030, 0.049 };
    private static readonly double[] KnuckleY = { 0.020, 0.042, 0.044, 0.042, 0.038 };
    private static readonly double[][] SegmentLengths =
    {
        new[] { 0.030, 0.026, 0.020 },   // 拇指
        new[] { 0.040, 0.026, 0.020 },   // 食指
        new[] { 0.045, 0.028, 0.021 },   // 中指
        new[] { 0.042, 0.026, 0.020 },   // 无名指
        new[] { 0.034, 0.021, 0.017 },   // 小指
    };
    private static readonly double[] FingerWidth = { 0.016, 0.015, 0.014, 0.013, 0.012 };
    private static readonly double[] FingerSplayDeg = { -38, -8, 0, 8, 16 };

    private readonly AxisAngleRotation3D[] _joints = new AxisAngleRotation3D[FingerCount * 3];
    private readonly AxisAngleRotation3D[] _splayRotation = new AxisAngleRotation3D[FingerCount];
    private readonly double[] _curlDeg = new double[FingerCount];
    private readonly double[] _splayDeg = new double[FingerCount];
    private readonly double[] _splayBaseline = new double[FingerCount];
    private readonly bool[] _splayBaselineReady = new bool[FingerCount];
    private readonly SphereMarker[] _markers = new SphereMarker[6];
    private readonly QuaternionRotation3D _handRotation = new(new Quaternion(1, 0, 0, 0));
    private bool _handBuilt;

    public ImuPage()
    {
        InitializeComponent();
        Loaded += (_, _) => EnsureHandBuilt();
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

        if (summary is not null && CalibrationSummaryText is not null)
        {
            CalibrationSummaryText.Text = summary;
        }

        if (CalibrationStepText is null)
        {
            return;
        }

        if (step is null)
        {
            CalibrationStepText.Visibility = Visibility.Collapsed;
        }
        else
        {
            CalibrationStepText.Text = step;
            CalibrationStepText.Visibility = Visibility.Visible;
        }
    }

    public void UpdatePoses(
        double[] w, double[] x, double[] y, double[] z,
        bool[] seen, double[] ageSeconds,
        int sensorCount = -1, double frameAgeSeconds = double.MaxValue)
    {
        if (QuatStatusText is null)
        {
            return;
        }

        EnsureHandBuilt();

        var any = false;
        var handFresh = seen[0] && ageSeconds[0] <= 2.0;

        for (var i = 0; i < 6; i++)
        {
            var fresh = seen[i] && ageSeconds[i] <= 2.0;
            any |= fresh;

            if (!fresh)
            {
                SetRow(i, "-", "-", "-");
                if (_markers[i] is not null)
                {
                    _markers[i].SetOpacity(0.18);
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

            if (_markers[i] is not null)
            {
                _markers[i].SetOpacity(1.0);
                _markers[i].SetColor(Color.FromRgb(0x4C, 0x8B, 0xD8));
            }

            if (i == 0)
            {
                QuatText.Text = $"q = ({q.W:0.0000}, {q.X:0.0000}, {q.Y:0.0000}, {q.Z:0.0000})";
                _handRotation.Quaternion = q;
            }
            else if (handFresh)
            {
                var handQ = new Quaternion(w[0], x[0], y[0], z[0]);
                handQ.Normalize();

                // ① curl：手指相对手背姿态的 pitch（原样照 ImmersiveGloves）
                var rel = Multiply(handQ, Conjugate(q));
                var curlRaw = ToEuler(rel).Pitch;

                // ② 死区处理（照 ImmersiveGloves：接近伸直时数值乱跳）
                if (curlRaw > 60 && curlRaw < 181)
                {
                    curlRaw = -180;
                }
                else if (curlRaw > 0 && curlRaw <= 60)
                {
                    curlRaw = 0;
                }

                // 统一到 0~95：0=伸直，95=握紧
                var curl = Math.Clamp(curlRaw < 0 ? 95 + curlRaw : curlRaw, 0, 95);

                // ③ splay：先把 curl 从姿态里除掉，再取 yaw
                var curlRad = curl * Math.PI / 180.0;
                var curlQ = AxisAngle(curlRad, new Vector3D(1, 0, 0));
                var decurled = Multiply(curlQ, q);
                var decurledToHand = Multiply(handQ, Conjugate(decurled));
                var splayRaw = ToEuler(decurledToHand).Yaw;

                // 无磁力计 → yaw 会漂：手指接近伸直时用慢速跟踪把基线拉过去
                var fi = i - 1;
                if (!_splayBaselineReady[fi])
                {
                    _splayBaseline[fi] = splayRaw;
                    _splayBaselineReady[fi] = true;
                }
                else if (curl < 12)
                {
                    _splayBaseline[fi] += (splayRaw - _splayBaseline[fi]) * 0.02;
                }

                var splay = Math.Clamp(splayRaw - _splayBaseline[fi], -45, 45);

                _curlDeg[fi] = curl;
                _splayDeg[fi] = splay;
                ApplyCurl(i, curl);
                ApplySplay(fi, splay);
            }
        }

        UpdateCurlSummary();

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

    /// <summary>显示后端实际算出的 curl / splay（驱动收到的那份），以及手指是否静止。</summary>
    public void UpdateImuOutputs(double[] curl, double[] splay, double[] stillSeconds)
    {
        if (OutputSummaryText is null)
        {
            return;
        }

        var names = new[] { "拇", "食", "中", "无名", "小" };
        var parts = new List<string>();
        for (var f = 0; f < Math.Min(FingerCount, Math.Min(curl.Length, splay.Length)); f++)
        {
            var still = stillSeconds is not null && f < stillSeconds.Length && stillSeconds[f] >= 1.0;
            parts.Add($"{names[f]} {curl[f]:0.00}/{splay[f]:+0.00;-0.00;0.00}{(still ? "静" : "")}");
        }

        OutputSummaryText.Text = parts.Count == 0
            ? "输出：等待 IMU 数据"
            : "输出 curl/splay：" + string.Join("  ", parts);
    }

    private void UpdateCurlSummary()
    {
        if (CurlSummaryText is null)
        {
            return;
        }

        var names = new[] { "拇指", "食指", "中指", "无名指", "小指" };
        var parts = new List<string>();
        for (var f = 0; f < FingerCount; f++)
        {
            if (_splayBaselineReady[f])
            {
                parts.Add($"{names[f]} {_curlDeg[f]:0}°/{_splayDeg[f]:+0;-0;0}°");
            }
        }

        CurlSummaryText.Text = parts.Count == 0
            ? "弯曲 / 张开：等待手指 IMU 数据"
            : "弯曲 / 张开：" + string.Join("   ", parts);
    }

    /// <summary>splay：手指根部绕 Z 轴张开/并拢。</summary>
    private void ApplySplay(int index, double splayDeg)
    {
        if (index < 0 || index >= FingerCount)
        {
            return;
        }

        var joint = _splayRotation[index];
        if (joint is not null)
        {
            joint.Angle = FingerSplayDeg[index] + splayDeg;
        }
    }

    /// <summary>把 curl（度）分配到三节：近节 45%、中节 35%、远节 20%。</summary>
    private void ApplyCurl(int fingerSlot, double curlDeg)
    {
        var index = fingerSlot - 1;   // 0..4
        if (index < 0 || index >= FingerCount)
        {
            return;
        }

        var curl = Math.Clamp(curlDeg, -10, 100);
        for (var seg = 0; seg < 3; seg++)
        {
            var ratio = seg switch { 0 => 0.45, 1 => 0.35, _ => 0.20 };
            var joint = _joints[index * 3 + seg];
            if (joint is not null)
            {
                joint.Angle = curl * ratio;
            }
        }
    }

    private void EnsureHandBuilt()
    {
        if (_handBuilt || HandViewport is null)
        {
            return;
        }

        _handBuilt = true;

        HandViewport.Camera = new PerspectiveCamera(
            new Point3D(0.22, -0.26, 0.30),
            new Vector3D(-0.22, 0.20, -0.30),
            new Vector3D(0, 0, 1),
            45);

        var root = new Model3DGroup();
        root.Children.Add(new AmbientLight(Color.FromRgb(0x70, 0x7A, 0x86)));
        root.Children.Add(new DirectionalLight(Color.FromRgb(0xE0, 0xEA, 0xF6), new Vector3D(-0.5, 0.9, -0.7)));
        root.Children.Add(new DirectionalLight(Color.FromRgb(0x60, 0x70, 0x80), new Vector3D(0.7, -0.3, 0.6)));

        var handGroup = new Model3DGroup();
        handGroup.Transform = new RotateTransform3D(_handRotation);

        var bodyMaterial = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x3E, 0x4E, 0x64)));
        var fingerMaterial = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x5A, 0x8F, 0xD8)));

        // 手掌
        handGroup.Children.Add(Box(0.090, 0.076, 0.020, bodyMaterial, new Point3D(0.008, 0.030, 0)));

        for (var f = 0; f < FingerCount; f++)
        {
            var width = FingerWidth[f];
            var holder = new Model3DGroup();
            var ht = new Transform3DGroup();
            var splayJoint = new AxisAngleRotation3D(new Vector3D(0, 0, 1), FingerSplayDeg[f]);
            _splayRotation[f] = splayJoint;
            ht.Children.Add(new RotateTransform3D(splayJoint));
            ht.Children.Add(new TranslateTransform3D(KnuckleX[f], KnuckleY[f], 0));
            holder.Transform = ht;

            Model3DGroup chain = BuildFinger(f, 0, width, fingerMaterial);
            holder.Children.Add(chain);
            handGroup.Children.Add(holder);

            // 指根处的 IMU 标记
            var marker = new SphereMarker(handGroup, new Point3D(KnuckleX[f], KnuckleY[f], 0.012),
                0.010, Color.FromRgb(0x4C, 0x8B, 0xD8));
            _markers[f + 1] = marker;
        }

        // 手背中心标记
        _markers[0] = new SphereMarker(handGroup, new Point3D(0.008, 0.030, 0.014), 0.011,
            Color.FromRgb(0x4C, 0x8B, 0xD8));

        root.Children.Add(handGroup);
        HandViewport.Children.Add(new ModelVisual3D { Content = root });
    }

    private Model3DGroup BuildFinger(int finger, int segment, double width, Material material)
    {
        var length = SegmentLengths[finger][segment];

        var rotation = new AxisAngleRotation3D(new Vector3D(1, 0, 0), 0);
        _joints[finger * 3 + segment] = rotation;

        var group = new Model3DGroup();
        var transform = new Transform3DGroup();
        transform.Children.Add(new RotateTransform3D(rotation));
        group.Transform = transform;

        // 骨头：从局部原点沿 +Y 生长
        group.Children.Add(Box(width, length * 0.92, width * 0.6, material,
            new Point3D(0, length / 2, 0)));

        if (segment < 2)
        {
            var child = BuildFinger(finger, segment + 1, width * 0.94, material);
            var childHolder = new Model3DGroup { Transform = new TranslateTransform3D(0, length, 0) };
            childHolder.Children.Add(child);
            group.Children.Add(childHolder);
        }

        return group;
    }

    private static GeometryModel3D Box(double width, double height, double depth, Material material, Point3D center)
    {
        var hw = width / 2;
        var hh = height / 2;
        var hd = depth / 2;

        var mesh = new MeshGeometry3D();
        var positions = new Point3DCollection();
        var indices = new Int32Collection();
        var normals = new Vector3DCollection();

        void Quad(Point3D a, Point3D b, Point3D c, Point3D d, Vector3D n)
        {
            var i0 = positions.Count;
            positions.Add(a); positions.Add(b); positions.Add(c); positions.Add(d);
            for (var i = 0; i < 4; i++) { normals.Add(n); }
            indices.Add(i0); indices.Add(i0 + 1); indices.Add(i0 + 2);
            indices.Add(i0); indices.Add(i0 + 2); indices.Add(i0 + 3);
        }

        var x0 = center.X - hw; var x1 = center.X + hw;
        var y0 = center.Y - hh; var y1 = center.Y + hh;
        var z0 = center.Z - hd; var z1 = center.Z + hd;

        Quad(new Point3D(x0, y1, z0), new Point3D(x1, y1, z0), new Point3D(x1, y1, z1), new Point3D(x0, y1, z1), new Vector3D(0, 1, 0));
        Quad(new Point3D(x0, y0, z1), new Point3D(x1, y0, z1), new Point3D(x1, y0, z0), new Point3D(x0, y0, z0), new Vector3D(0, -1, 0));
        Quad(new Point3D(x1, y0, z0), new Point3D(x1, y1, z0), new Point3D(x0, y1, z0), new Point3D(x0, y0, z0), new Vector3D(0, 0, -1));
        Quad(new Point3D(x0, y0, z1), new Point3D(x0, y1, z1), new Point3D(x1, y1, z1), new Point3D(x1, y0, z1), new Vector3D(0, 0, 1));
        Quad(new Point3D(x0, y0, z0), new Point3D(x0, y1, z0), new Point3D(x0, y1, z1), new Point3D(x0, y0, z1), new Vector3D(-1, 0, 0));
        Quad(new Point3D(x1, y0, z1), new Point3D(x1, y1, z1), new Point3D(x1, y1, z0), new Point3D(x1, y0, z0), new Vector3D(1, 0, 0));

        mesh.Positions = positions;
        mesh.TriangleIndices = indices;
        mesh.Normals = normals;
        return new GeometryModel3D(mesh, material);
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

    private static Quaternion AxisAngle(double radians, Vector3D axis)
    {
        var half = radians * 0.5;
        var sin = Math.Sin(half);
        return new Quaternion(axis.X * sin, axis.Y * sin, axis.Z * sin, Math.Cos(half));
    }

    private static Quaternion Conjugate(Quaternion q) => new(-q.X, -q.Y, -q.Z, q.W);

    private static Quaternion Multiply(Quaternion a, Quaternion b) => new(
        a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z,
        a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
        a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
        a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W);

    private static (double Roll, double Pitch, double Yaw) ToEuler(Quaternion q)
    {
        var roll = Math.Atan2(2 * (q.W * q.X + q.Y * q.Z), 1 - 2 * (q.X * q.X + q.Y * q.Y));
        var sinP = Math.Clamp(2 * (q.W * q.Y - q.Z * q.X), -1, 1);
        var pitch = Math.Asin(sinP);
        var yaw = Math.Atan2(2 * (q.W * q.Z + q.X * q.Y), 1 - 2 * (q.Y * q.Y + q.Z * q.Z));
        const double rad2deg = 180.0 / Math.PI;
        return (roll * rad2deg, pitch * rad2deg, yaw * rad2deg);
    }

    /// <summary>用很小的立方体当 IMU 标记（可改透明度/颜色）。</summary>
    private sealed class SphereMarker
    {
        private readonly Model3DGroup _group;
        private readonly GeometryModel3D _model;

        public SphereMarker(Model3DGroup parent, Point3D position, double size, Color color)
        {
            _model = Box(size, size, size, new DiffuseMaterial(new SolidColorBrush(color)), new Point3D(0, 0, 0));
            _group = new Model3DGroup { Transform = new TranslateTransform3D(position.X, position.Y, position.Z) };
            _group.Children.Add(_model);
            parent.Children.Add(_group);
        }

        public void SetOpacity(double opacity)
        {
            if (_model.Material is DiffuseMaterial material && material.Brush is SolidColorBrush brush)
            {
                _model.Material = new DiffuseMaterial(new SolidColorBrush(brush.Color) { Opacity = opacity });
            }
        }

        public void SetColor(Color color)
        {
            var opacity = 1.0;
            if (_model.Material is DiffuseMaterial material && material.Brush is SolidColorBrush brush)
            {
                opacity = brush.Opacity;
            }

            _model.Material = new DiffuseMaterial(new SolidColorBrush(color) { Opacity = opacity });
        }
    }
}
