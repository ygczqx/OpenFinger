from pathlib import Path

CTL = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control"

(CTL / "Pages" / "PreviewPage.xaml.cs").write_text('''using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Color = System.Windows.Media.Color;

namespace OpenFinger.Control.Pages;

/// <summary>
/// VRChat 风格手部骨架预览（右手）。
/// 骨骼是真父子链：近节挂在掌指关节上，中节挂在近节末端，远节挂在中节末端，
/// 所以弯曲时会像真手指一样逐级累加，而不是三节绕同一个点乱转。
/// </summary>
public partial class PreviewPage : UserControl
{
    // 五指根部的 X 位置（右手：拇指在 -X，小指在 +X）
    private static readonly double[] FingerX = { -0.032, -0.011, 0.011, 0.032, 0.051 };
    // 三段长度：近节 / 中节 / 远节（拇指稍短）
    private static readonly double[] FingerLengths = { 0.026, 0.022, 0.018 };
    // 五指粗细
    private static readonly double[] FingerWidth = { 0.0150, 0.0140, 0.0132, 0.0124, 0.0112 };
    // 五指外张角（绕 Z 轴，度）
    private static readonly double[] FingerSpread = { -52, -10, -2, 6, 14 };
    // 三关节在满弯曲时的角度（近节 / 中节 / 远节）
    private static readonly double[] JointAngles = { 38, 62, 46 };

    private const double KnuckleY = 0.042;   // 掌指关节高度

    private readonly List<AxisAngleRotation3D> _joints = new();
    private Model3DGroup? _handGroup;
    private Material _fingerMaterial = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x5A, 0x8F, 0xD8)));
    private Material _bodyMaterial = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x3A, 0x48, 0x5C)));
    private bool _built;

    public PreviewPage()
    {
        InitializeComponent();
        Loaded += (_, _) => EnsureBuilt();
    }

    /// <summary>由主窗口周期调用：按右手五指弯曲度更新姿态。</summary>
    public void UpdateHand(IReadOnlyList<FingerRuntimeVm>? fingers)
    {
        try
        {
            EnsureBuilt();

            if (fingers is null || fingers.Count < 5 || _joints.Count < 15)
            {
                return;
            }

            for (var f = 0; f < 5; f++)
            {
                var bend = Math.Clamp(fingers[f].Bend, 0, 1);
                for (var s = 0; s < 3; s++)
                {
                    _joints[f * 3 + s].Angle = JointAngles[s] * bend;
                }
            }
        }
        catch
        {
            // 预览只是辅助显示，任何异常都不应影响主界面
        }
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

        HandViewport.Camera = new PerspectiveCamera(
            new Point3D(0.30, 0.26, 0.40),
            new Vector3D(-0.30, -0.20, -0.40),
            new Vector3D(0, 1, 0),
            42);

        var root = new Model3DGroup();
        root.Children.Add(new AmbientLight(Color.FromRgb(0x60, 0x6A, 0x76)));
        root.Children.Add(new DirectionalLight(Color.FromRgb(0xD0, 0xDA, 0xE6), new Vector3D(-0.4, -0.9, -0.6)));
        root.Children.Add(new DirectionalLight(Color.FromRgb(0x70, 0x80, 0x90), new Vector3D(0.6, -0.4, 0.7)));

        _handGroup = new Model3DGroup();
        root.Children.Add(_handGroup);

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
        _joints.Clear();

        // 腕部 + 手掌（静态网格）
        _handGroup.Children.Add(Box(0.062, 0.024, 0.034, _bodyMaterial, new Point3D(0, 0.010, 0)));
        _handGroup.Children.Add(Box(0.086, 0.018, 0.076, _bodyMaterial, new Point3D(0, 0.030, 0)));

        for (var f = 0; f < 5; f++)
        {
            BuildFinger(f);
        }
    }

    /// <summary>
    /// 建一根手指：返回链条根节点。
    /// 每节自身只绕 X 轴转（枢轴在自己根部），子节通过"平移父节长度"挂到父节上，
    /// 于是旋转自然逐级累加。
    /// </summary>
    private void BuildFinger(int index)
    {
        if (_handGroup is null)
        {
            return;
        }

        var width = FingerWidth[index];
        var chain = BuildSegment(index, 0, width);

        // 手指根部：先按外张角绕 Z 转，再平移到掌指关节
        var holder = new Model3DGroup();
        var holderTransform = new Transform3DGroup();
        holderTransform.Children.Add(new RotateTransform3D(
            new AxisAngleRotation3D(new Vector3D(0, 0, 1), FingerSpread[index])));
        holderTransform.Children.Add(new TranslateTransform3D(FingerX[index], KnuckleY, 0));
        holder.Transform = holderTransform;
        holder.Children.Add(chain);

        _handGroup.Children.Add(holder);
    }

    private Model3DGroup BuildSegment(int finger, int segment, double width)
    {
        var length = FingerLengths[segment];

        // 本节的关节旋转（枢轴 = 局部原点 = 本节根部）
        var rotation = new AxisAngleRotation3D(new Vector3D(1, 0, 0), 0);
        _joints.Add(rotation);

        var group = new Model3DGroup();
        var transform = new Transform3DGroup();
        transform.Children.Add(new RotateTransform3D(rotation));
        group.Transform = transform;

        // 骨头：从局部原点沿 +Y 长到 length
        group.Children.Add(Box(width, length * 0.90, width * 0.55, _fingerMaterial,
            new Point3D(0, length / 2, 0)));

        if (segment < 2)
        {
            // 子节：平移到本节末端，再挂到本节上
            var child = BuildSegment(finger, segment + 1, width);
            var childHolder = new Model3DGroup();
            childHolder.Transform = new TranslateTransform3D(0, length, 0);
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
''', encoding="utf-8")
print("rewritten: PreviewPage（真父子骨骼链）")
