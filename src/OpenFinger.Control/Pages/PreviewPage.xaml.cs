using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Color = System.Windows.Media.Color;

namespace OpenFinger.Control.Pages;

/// <summary>
/// VRChat 手部骨架预览（右手）。
/// 完全对齐驱动 SkeletonPoseBuilder.cpp 的骨架定义：
///   · 每指 = 掌骨(Metacarpal) + 近节(Proximal) + 中节(Intermediate) + 远节(Distal)，拇指只有 3 节
///   · 骨长取 kFingerJointLengths
///   · 弯曲角取 ApplyThumbBend / ApplyFingerBend（bend = 1.0 时的角度）
/// 骨骼是真父子链，弯曲逐级累加。
/// </summary>
public partial class PreviewPage : UserControl
{
    private const double Scale = 0.55;   // 驱动用的是真实米制尺寸（中指总长 0.18m），预览缩小显示

    // 驱动 kFingerJointLengths（米）：掌骨 / 近节 / 中节 / 远节
    private static readonly double[][] BoneLengths =
    {
        new[] { 0.050, 0.050, 0.035, 0.025 },   // 拇指（只有 3 节）
        new[] { 0.030, 0.073, 0.045, 0.025 },   // 食指
        new[] { 0.010, 0.091, 0.049, 0.030 },   // 中指
        new[] { 0.020, 0.073, 0.045, 0.030 },   // 无名指
        new[] { 0.030, 0.067, 0.030, 0.025 },   // 小指
    };

    // 驱动弯曲角（bend = 1.0）：掌骨 / 近节 / 中节 / 远节
    private static readonly double[][] BendAngles =
    {
        new[] { 10.0, 40.0,  0.0, 55.0 },   // 拇指：掌骨 10°、近节 40°、远节 55°
        new[] {  5.0, 70.0, 90.0, 60.0 },   // 食指
        new[] {  5.0, 75.0, 95.0, 65.0 },   // 中指
        new[] {  5.0, 78.0, 95.0, 65.0 },   // 无名指
        new[] {  5.0, 82.0, 98.0, 70.0 },   // 小指
    };

    // 掌骨根部（腕侧）与掌指关节位置；右手：拇指在 -X 侧
    private static readonly Point3D[] MetacarpalRoot =
    {
        new(-0.024, 0.004, 0.004),   // 拇指掌骨从腕部外侧伸出
        new(-0.010, 0.008, 0.000),
        new( 0.001, 0.008, 0.000),
        new( 0.012, 0.008, 0.000),
        new( 0.023, 0.008, 0.000),
    };

    private static readonly Point3D[] Knuckle =
    {
        new(-0.040, 0.018, 0.010),   // 拇指：偏低、偏前，形成虎口
        new(-0.014, 0.036, 0.000),
        new( 0.008, 0.038, 0.000),
        new( 0.029, 0.035, 0.000),
        new( 0.047, 0.030, 0.000),
    };

    private static readonly double[] BoneWidth = { 0.0165, 0.0140, 0.0132, 0.0124, 0.0112 };

    private readonly List<AxisAngleRotation3D>[] _joints = new List<AxisAngleRotation3D>[5];
    private readonly List<double>[] _maxAngles = new List<double>[5];

    private Model3DGroup? _handGroup;
    private readonly AxisAngleRotation3D _rotateY = new(new Vector3D(0, 1, 0), -25);
    private readonly AxisAngleRotation3D _rotateX = new(new Vector3D(1, 0, 0), 12);
    private bool _dragging;
    private Point _lastMouse;
    private Material _fingerMaterial = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x5A, 0x8F, 0xD8)));
    private Material _bodyMaterial = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x3A, 0x48, 0x5C)));
    private bool _built;

    public PreviewPage()
    {
        InitializeComponent();
        for (var i = 0; i < 5; i++)
        {
            _joints[i] = new List<AxisAngleRotation3D>();
            _maxAngles[i] = new List<double>();
        }

        Loaded += (_, _) => EnsureBuilt();
    }

    /// <summary>由主窗口周期调用：按右手五指弯曲度更新姿态（0~1）。</summary>
    public void UpdateHand(IReadOnlyList<FingerRuntimeVm>? fingers)
    {
        try
        {
            EnsureBuilt();

            if (fingers is null || fingers.Count < 5)
            {
                return;
            }

            for (var f = 0; f < 5; f++)
            {
                var bend = Math.Clamp(fingers[f].Bend, 0, 1);
                for (var b = 0; b < _joints[f].Count; b++)
                {
                    _joints[f][b].Angle = _maxAngles[f][b] * bend;
                }
            }
        }
        catch
        {
            // 预览只是辅助显示，任何异常都不应影响主界面
        }
    }

    private void OnHandMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _dragging = true;
        _lastMouse = e.GetPosition(HandHost);
        HandHost.CaptureMouse();
    }

    private void OnHandMouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _dragging = false;
        HandHost.ReleaseMouseCapture();
    }

    private void OnHandMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        var now = e.GetPosition(HandHost);
        var dx = now.X - _lastMouse.X;
        var dy = now.Y - _lastMouse.Y;
        _lastMouse = now;

        _rotateY.Angle += dx * 0.55;
        _rotateX.Angle = Math.Clamp(_rotateX.Angle + dy * 0.55, -85, 85);
    }

    private void EnsureBuilt()
    {
        if (_built)
        {
            return;
        }

        _built = true;

        if (TryFindResource("BrushPrimary") is Brush primary)
        {
            _fingerMaterial = new DiffuseMaterial(primary);
        }

        if (TryFindResource("BrushPanelAlt") is Brush panel)
        {
            _bodyMaterial = new DiffuseMaterial(panel);
        }

        // 相机再拉远一些，整只手完整入镜
        HandViewport.Camera = new PerspectiveCamera(
            new Point3D(0.20, 0.15, 0.30),
            new Vector3D(-0.20, -0.10, -0.30),
            new Vector3D(0, 1, 0),
            40);

        var root = new Model3DGroup();
        root.Children.Add(new AmbientLight(Color.FromRgb(0x60, 0x6A, 0x76)));
        root.Children.Add(new DirectionalLight(Color.FromRgb(0xD0, 0xDA, 0xE6), new Vector3D(-0.4, -0.9, -0.6)));
        root.Children.Add(new DirectionalLight(Color.FromRgb(0x70, 0x80, 0x90), new Vector3D(0.6, -0.4, 0.7)));

        // 旋转组：让整只手绕自身中心旋转（手的高度中点在 y≈0.048）
        var rotateGroup = new Model3DGroup();
        var rotateTransform = new Transform3DGroup();
        rotateTransform.Children.Add(new RotateTransform3D(_rotateX));
        rotateTransform.Children.Add(new RotateTransform3D(_rotateY));
        rotateGroup.Transform = rotateTransform;

        var centerer = new Model3DGroup { Transform = new TranslateTransform3D(0, -0.048, 0) };
        _handGroup = new Model3DGroup();
        centerer.Children.Add(_handGroup);
        rotateGroup.Children.Add(centerer);
        root.Children.Add(rotateGroup);

        HandViewport.Children.Add(new ModelVisual3D { Content = root });

        BuildHand();
    }

    private void BuildHand()
    {
        if (_handGroup is null)
        {
            return;
        }

        _handGroup.Children.Clear();
        foreach (var list in _joints)
        {
            list.Clear();
        }

        foreach (var list in _maxAngles)
        {
            list.Clear();
        }

        // 腕部（静态）
        _handGroup.Children.Add(Box(0.052 * Scale / 0.55, 0.020, 0.030, _bodyMaterial, new Point3D(0, 0.002, 0)));

        for (var f = 0; f < 5; f++)
        {
            BuildFinger(f);
        }
    }

    /// <summary>建一根手指：掌骨从腕部伸到掌指关节，再挂三段指骨。</summary>
    private void BuildFinger(int index)
    {
        if (_handGroup is null)
        {
            return;
        }

        var width = BoneWidth[index];
        var root = MetacarpalRoot[index];
        var knuckle = Knuckle[index];

        // 掌骨：从根部指向掌指关节
        var dx = knuckle.X - root.X;
        var dy = knuckle.Y - root.Y;
        var dz = knuckle.Z - root.Z;
        var length = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        var splayZ = Math.Atan2(dx, dy) * 180.0 / Math.PI;
        var leanX = -Math.Atan2(dz, Math.Max(dy, 1e-6)) * 180.0 / Math.PI;

        var segments = new List<(double Length, double Angle)>();
        if (index == 0)
        {
            // 拇指：掌骨 + 近节 + 远节（驱动里拇指只有 3 节）
            segments.Add((length, BendAngles[0][0]));
            segments.Add((BoneLengths[0][1] * Scale, BendAngles[0][1]));
            segments.Add((BoneLengths[0][2] * Scale, BendAngles[0][3]));
        }
        else
        {
            segments.Add((length, BendAngles[index][0]));
            segments.Add((BoneLengths[index][1] * Scale, BendAngles[index][1]));
            segments.Add((BoneLengths[index][2] * Scale, BendAngles[index][2]));
            segments.Add((BoneLengths[index][3] * Scale, BendAngles[index][3]));
        }

        // 链条：第 0 节带掌骨方向（侧张 + 前倾），其后各节只做屈曲
        var holder = new Model3DGroup();
        var holderTransform = new Transform3DGroup();
        holderTransform.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), splayZ)));
        if (Math.Abs(leanX) > 0.01)
        {
            holderTransform.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), leanX)));
        }

        holderTransform.Children.Add(new TranslateTransform3D(root.X, root.Y, root.Z));
        holder.Transform = holderTransform;
        holder.Children.Add(BuildSegment(index, segments, 0, width));
        _handGroup.Children.Add(holder);
    }

    private Model3DGroup BuildSegment(int finger, List<(double Length, double Angle)> segments, int segment, double width)
    {
        var (length, angle) = segments[segment];

        var rotation = new AxisAngleRotation3D(new Vector3D(1, 0, 0), 0);
        _joints[finger].Add(rotation);
        _maxAngles[finger].Add(angle);

        var group = new Model3DGroup();
        var transform = new Transform3DGroup();
        transform.Children.Add(new RotateTransform3D(rotation));
        group.Transform = transform;

        group.Children.Add(Box(width, length * 0.92, width * 0.62, _fingerMaterial,
            new Point3D(0, length / 2, 0)));

        if (segment + 1 < segments.Count)
        {
            var child = BuildSegment(finger, segments, segment + 1, width * 0.94);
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
            positions.Add(a);
            positions.Add(b);
            positions.Add(c);
            positions.Add(d);
            for (var i = 0; i < 4; i++)
            {
                normals.Add(n);
            }

            indices.Add(i0);
            indices.Add(i0 + 1);
            indices.Add(i0 + 2);
            indices.Add(i0);
            indices.Add(i0 + 2);
            indices.Add(i0 + 3);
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
}
