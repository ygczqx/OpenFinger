using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using OpenFinger.Control.Preview;
using Color = System.Windows.Media.Color;

namespace OpenFinger.Control.Controls;

/// <summary>
/// 单手 3D 预览：只画手指的 3 段骨骼 + 手背 1 个参考点，共 16 个标注。
///   * 手背点：琥珀色（唯一的一个方块标记）；
///   * 五指 × 3 段骨骼；
///   * 每指最后一段（指尖）用青色，便于一眼看出指尖位置。
/// 只吃 IMU 侧的 curl / splay，不读电位器数据。
/// </summary>
public partial class HandPreview3D : UserControl
{
    private const int FingerCount = 5;
    private const int SegmentsPerFinger = 3;

    /// <summary>每根手指骨骼链的起点：0=拇指 … 4=小指（与 OpenVR 骨骼顺序一致）。</summary>
    private static readonly int[] FingerStart = { 2, 6, 11, 16, 21 };

    /// <summary>每根手指骨骼链的长度：拇指 4 根，其余各 5 根。</summary>
    private static readonly int[] FingerLength = { 4, 5, 5, 5, 5 };

    private const int WristBone = 1;

    private const double BoneThickness = 0.0045;
    private const double MarkerSize = 0.020;
    private const double ViewScale = 6.0;

    private readonly Model3DGroup _root = new();
    private readonly Transform3DGroup _rootTransform = new();
    private readonly MatrixTransform3D _basisTransform = new();

    // 每指 3 段，段索引 = finger * 3 + segment
    private readonly MatrixTransform3D[] _segmentTransforms = new MatrixTransform3D[FingerCount * SegmentsPerFinger];
    // 手背那一个参考点
    private readonly TranslateTransform3D _wristTransform = new();

    private readonly RotateTransform3D _orbitYaw;
    private readonly RotateTransform3D _orbitPitch;

    private bool _built;
    private bool _right = true;
    private bool _dragging;
    private Point _lastMouse;
    private double _distance = 1.8;

    public HandPreview3D()
    {
        InitializeComponent();

        _orbitYaw = new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0));
        _orbitPitch = new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), -12));

        // Transform3DGroup 按顺序应用：先基变换（居中+摆正）→ 轨道旋转 → 缩放
        _rootTransform.Children.Add(_basisTransform);
        _rootTransform.Children.Add(_orbitYaw);
        _rootTransform.Children.Add(_orbitPitch);
        _rootTransform.Children.Add(new ScaleTransform3D(ViewScale, ViewScale, ViewScale));
        _root.Transform = _rootTransform;

        Loaded += (_, _) => EnsureBuilt();
    }

    /// <summary>更新预览：右手/左手 + 五指弯曲 + 五指张开。</summary>
    public void UpdatePose(bool right, IReadOnlyList<float> curls, IReadOnlyList<float>? splays)
    {
        EnsureBuilt();
        if (!_built)
        {
            return;
        }

        if (right != _right)
        {
            _right = right;
            ApplyHandBasis(right);
        }

        var local = HandPose.Evaluate(right, curls, splays);
        var world = HandPose.ComputeWorld(local);

        // 手背参考点（唯一的方块标记）
        var wrist = world[WristBone].Position;
        _wristTransform.OffsetX = wrist.X;
        _wristTransform.OffsetY = wrist.Y;
        _wristTransform.OffsetZ = wrist.Z;

        for (var finger = 0; finger < FingerCount; finger++)
        {
            // 取该手指骨骼链的最后 4 根 → 3 段（拇指 4 根全用，其余跳过掌骨）
            var start = FingerStart[finger];
            var length = FingerLength[finger];
            var first = start + (length - 4);

            for (var segment = 0; segment < SegmentsPerFinger; segment++)
            {
                var from = first + segment;
                var to = from + 1;

                var transform = _segmentTransforms[(finger * SegmentsPerFinger) + segment];
                if (transform is not null)
                {
                    transform.Matrix = BuildSegmentMatrix(world[from].Position, world[to].Position, BoneThickness);
                }
            }
        }

        ShowHand();
    }

    /// <summary>没有 IMU 数据时显示的提示文字，同时把骨架隐藏掉（避免留下上一帧的姿态）。</summary>
    public void ShowHint(string text)
    {
        EnsureBuilt();
        if (HintText is null)
        {
            return;
        }

        HintText.Text = text;
        HintText.Visibility = Visibility.Visible;
        _root.Transform = new ScaleTransform3D(0, 0, 0);
    }

    /// <summary>恢复显示骨架。</summary>
    private void ShowHand()
    {
        _root.Transform = _rootTransform;
        if (HintText is not null)
        {
            HintText.Visibility = Visibility.Collapsed;
        }
    }

    private void EnsureBuilt()
    {
        if (_built)
        {
            return;
        }

        _built = true;

        var lights = new Model3DGroup();
        lights.Children.Add(new AmbientLight(Color.FromRgb(0x74, 0x78, 0x80)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(0xE8, 0xEC, 0xF2), new Vector3D(-0.4, -0.5, -0.8)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(0x50, 0x58, 0x64), new Vector3D(0.6, 0.3, 0.7)));
        _root.Children.Add(lights);

        var segmentMesh = CreateUnitBox(fromOrigin: true);
        var markerMesh = CreateUnitBox(fromOrigin: false);

        var boneMaterial = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x76, 0x84, 0x94)));
        var tipMaterial = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0xE0)));
        var handPointMaterial = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)));

        for (var finger = 0; finger < FingerCount; finger++)
        {
            for (var segment = 0; segment < SegmentsPerFinger; segment++)
            {
                var isTip = segment == SegmentsPerFinger - 1;
                var transform = new MatrixTransform3D();
                _segmentTransforms[(finger * SegmentsPerFinger) + segment] = transform;
                _root.Children.Add(new GeometryModel3D(segmentMesh, isTip ? tipMaterial : boneMaterial)
                {
                    Transform = transform,
                });
            }
        }

        // 手背一个参考点（手指上不画任何方块，只靠骨段指示）
        {
            // 先缩放再平移：p' = p · Scale · Translate
            var group = new Transform3DGroup();
            group.Children.Add(new ScaleTransform3D(MarkerSize, MarkerSize, MarkerSize));
            group.Children.Add(_wristTransform);

            _root.Children.Add(new GeometryModel3D(markerMesh, handPointMaterial)
            {
                Transform = group,
            });
        }

        Viewport.Children.Add(new ModelVisual3D { Content = _root });
        Viewport.Camera = new PerspectiveCamera
        {
            FieldOfView = 40,
            UpDirection = new Vector3D(0, 1, 0),
            Position = new Point3D(0, 0, _distance),
            LookDirection = new Vector3D(0, 0, -_distance),
        };

        ApplyHandBasis(_right);
    }

    /// <summary>
    /// 把骨架模型坐标映射到取景坐标：
    /// 掌面横向 → 屏幕 X，腕→中指方向 → 屏幕 Y（朝上），掌面法线 → 屏幕 Z。
    /// 平移中心取「中指指根」（掌指关节），不再是手背腕骨 ——
    /// 这样手掌和手指大致上下对半分，取景更居中，旋转也是绕指根转。
    /// </summary>
    private void ApplyHandBasis(bool right)
    {
        var (bx, by, bz, _) = HandPose.HandBasis(right);
        var pivot = HandPose.MiddleFingerRoot(right);

        // WPF 是行向量约定（p' = p · M），基向量按列填
        var basis = new Matrix3D(
            bx.X, bx.Y, bx.Z, 0,
            by.X, by.Y, by.Z, 0,
            bz.X, bz.Y, bz.Z, 0,
            0, 0, 0, 1);

        var combined = new Matrix3D();
        combined.Translate(new Vector3D(-pivot.X, -pivot.Y, -pivot.Z));
        combined.Append(basis);

        _basisTransform.Matrix = combined;

        // 换中心后重新算取景距离，保证整只手都在视野里
        FitViewDistance(right, pivot, bx, by, bz);
    }

    /// <summary>按静止姿态的包围半径反算相机距离，避免换了中心后手被裁掉。</summary>
    private void FitViewDistance(bool right, Point3D pivot, Vector3D bx, Vector3D by, Vector3D bz)
    {
        var local = HandPose.Evaluate(right, Array.Empty<float>());
        var world = HandPose.ComputeWorld(local);

        var center = new Vector3D(pivot.X, pivot.Y, pivot.Z);
        double maxRadius = 0;
        foreach (var pose in world)
        {
            var d = pose.Position - center;
            var vx = Vector3D.DotProduct(d, bx);
            var vy = Vector3D.DotProduct(d, by);
            var vz = Vector3D.DotProduct(d, bz);
            var r = Math.Sqrt((vx * vx) + (vy * vy) + (vz * vz));
            if (r > maxRadius)
            {
                maxRadius = r;
            }
        }

        if (maxRadius < 1e-6)
        {
            maxRadius = 0.12;
        }

        // 透视相机：距离 = 半径 × 缩放 / tan(FOV/2)，再留 30% 余量
        var halfFov = (40.0 * 0.5) * Math.PI / 180.0;
        _distance = Math.Clamp(maxRadius * ViewScale / Math.Tan(halfFov) * 1.3, 0.6, 6.0);

        if (Viewport.Camera is PerspectiveCamera camera)
        {
            camera.Position = new Point3D(0, 0, _distance);
            camera.LookDirection = new Vector3D(0, 0, -_distance);
        }
    }

    /// <summary>把「沿 x 从 0 到 1」的单位盒映射成从 a 到 b 的细段。</summary>
    private static Matrix3D BuildSegmentMatrix(Vector3D a, Vector3D b, double thickness)
    {
        var d = b - a;
        if (d.Length < 1e-9)
        {
            d = new Vector3D(1, 0, 0);
        }

        var u = Math.Abs(d.X) < 0.9
            ? Vector3D.CrossProduct(d, new Vector3D(1, 0, 0))
            : Vector3D.CrossProduct(d, new Vector3D(0, 1, 0));
        if (u.Length < 1e-9)
        {
            u = new Vector3D(0, 0, 1);
        }

        u.Normalize();
        var v = Vector3D.CrossProduct(d, u);
        v.Normalize();

        // 列 1 = 段方向，列 2/3 = 截面方向，偏移 = 起点
        return new Matrix3D(
            d.X, d.Y, d.Z, 0,
            u.X * thickness, u.Y * thickness, u.Z * thickness, 0,
            v.X * thickness, v.Y * thickness, v.Z * thickness, 0,
            a.X, a.Y, a.Z, 1);
    }

    /// <param name="fromOrigin">true：x ∈ [0,1]（骨段）；false：以原点为中心（标记块）。</param>
    private static MeshGeometry3D CreateUnitBox(bool fromOrigin)
    {
        var x0 = fromOrigin ? 0.0 : -0.5;
        var x1 = 0.5;

        var mesh = new MeshGeometry3D();
        Point3D[] corners =
        {
            new(x0, -0.5, -0.5), new(x1, -0.5, -0.5), new(x1, 0.5, -0.5), new(x0, 0.5, -0.5),
            new(x0, -0.5, 0.5), new(x1, -0.5, 0.5), new(x1, 0.5, 0.5), new(x0, 0.5, 0.5),
        };

        foreach (var corner in corners)
        {
            mesh.Positions.Add(corner);
        }

        int[] indices =
        {
            0, 2, 1, 0, 3, 2,   // -Z
            4, 5, 6, 4, 6, 7,   // +Z
            1, 2, 6, 1, 6, 5,   // +X
            0, 4, 7, 0, 7, 3,   // -X
            3, 7, 6, 3, 6, 2,   // +Y
            0, 1, 5, 0, 5, 4,   // -Y
        };

        foreach (var index in indices)
        {
            mesh.TriangleIndices.Add(index);
        }

        return mesh;
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragging = true;
        _lastMouse = e.GetPosition(this);
        // 捕获在外层 Grid 上：拖动时即使划出控件区域也继续跟随
        InteractionSurface.CaptureMouse();
        e.Handled = true;
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        InteractionSurface.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void OnMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        var now = e.GetPosition(this);
        var dx = now.X - _lastMouse.X;
        var dy = now.Y - _lastMouse.Y;
        _lastMouse = now;

        if (Math.Abs(dx) > 0.01)
        {
            ((AxisAngleRotation3D)_orbitYaw.Rotation).Angle += dx * 0.5;
        }

        if (Math.Abs(dy) > 0.01)
        {
            var pitch = (AxisAngleRotation3D)_orbitPitch.Rotation;
            pitch.Angle = Math.Clamp(pitch.Angle + (dy * 0.5), -89, 89);
        }
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Viewport.Camera is not PerspectiveCamera camera)
        {
            return;
        }

        // 标记已处理，否则滚轮会被外层 ScrollViewer 吃掉变成翻页
        e.Handled = true;

        _distance = Math.Clamp(_distance * (e.Delta > 0 ? 0.9 : 1.1), 0.6, 6.0);
        camera.Position = new Point3D(0, 0, _distance);
        camera.LookDirection = new Vector3D(0, 0, -_distance);
    }
}
