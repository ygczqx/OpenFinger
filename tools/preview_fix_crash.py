"""Fix preview startup crash: build all 3D content in code, no x:Name on Freezables."""
from pathlib import Path

CTL = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control"

(CTL / "Pages" / "PreviewPage.xaml").write_text('''<UserControl x:Class="OpenFinger.Control.Pages.PreviewPage"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:controls="clr-namespace:OpenFinger.Control.Controls"
             xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
             xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
             mc:Ignorable="d">
    <ScrollViewer VerticalScrollBarVisibility="Auto">
        <StackPanel Margin="40,36,40,36" MaxWidth="1080">
            <controls:PageHeader Title="预览" Description="按 VRChat 手部骨架（Wrist + 五指各三段）实时渲染右手姿态。" />

            <Border Style="{StaticResource CardBorderStyle}" Padding="24">
                <StackPanel>
                    <TextBlock Text="右手骨架"
                               FontSize="13"
                               FontWeight="SemiBold"
                               Foreground="{DynamicResource BrushSubText}"
                               HorizontalAlignment="Center"
                               Margin="0,0,0,10" />

                    <Viewport3D x:Name="HandViewport" Width="640" Height="440" HorizontalAlignment="Center" />

                    <TextBlock Text="弯曲手指时，骨架会实时跟随（近节 / 中节 / 远节分别转动）。"
                               FontSize="12"
                               Foreground="{DynamicResource BrushSubText}"
                               HorizontalAlignment="Center"
                               Margin="0,10,0,0" />
                </StackPanel>
            </Border>
        </StackPanel>
    </ScrollViewer>
</UserControl>
''', encoding="utf-8")

(CTL / "Pages" / "PreviewPage.xaml.cs").write_text('''using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace OpenFinger.Control.Pages;

/// <summary>
/// VRChat 风格手部骨架预览：Wrist 为根，五指各三段（Proximal / Intermediate / Distal），
/// 拇指额外带掌骨。每节用长方体表示，按传感器弯曲度绕关节旋转。
/// 3D 内容全部在代码里构建，避免在 XAML 里给 Freezable 命名带来的问题。
/// </summary>
public partial class PreviewPage : UserControl
{
    // 手指根部 X 位置（右手：小指在 +X 侧）、三段长度、宽度、基础外张角
    private static readonly double[] FingerX = { -0.030, -0.010, 0.010, 0.030, 0.050 };
    private static readonly double[] FingerLengths = { 0.026, 0.024, 0.022 };
    private static readonly double[] FingerWidth = { 0.014, 0.013, 0.012 };
    private static readonly double[] FingerSpread = { -55, -4, 0, 4, 10 };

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
                    // 近节小、中节大、远节中等，接近真实握拳分布
                    _joints[f * 3 + s].Angle = s switch
                    {
                        0 => bend * 35,
                        1 => bend * 60,
                        _ => bend * 45,
                    };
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

        // 相机
        HandViewport.Camera = new PerspectiveCamera(
            new Point3D(0.30, 0.28, 0.40),
            new Vector3D(-0.30, -0.22, -0.40),
            new Vector3D(0, 1, 0),
            42);

        // 灯光
        var lights = new Model3DGroup();
        lights.Children.Add(new AmbientLight(Color.FromRgb(0x60, 0x6A, 0x76)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(0xD0, 0xDA, 0xE6), new Vector3D(-0.4, -0.9, -0.6)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(0x70, 0x80, 0x90), new Vector3D(0.6, -0.4, 0.7)));

        var root = new Model3DGroup();
        root.Children.Add(lights);

        _handGroup = new Model3DGroup();
        root.Children.Add(_handGroup);

        var visual = new ModelVisual3D { Content = root };
        HandViewport.Children.Add(visual);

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

        // 腕部 + 手掌
        _handGroup.Children.Add(Box(0.080, 0.022, 0.030, _bodyMaterial, new Point3D(0, 0.010, 0)));
        _handGroup.Children.Add(Box(0.084, 0.016, 0.078, _bodyMaterial, new Point3D(0, 0.030, 0)));

        for (var f = 0; f < 5; f++)
        {
            BuildFinger(f);
        }
    }

    private void BuildFinger(int index)
    {
        if (_handGroup is null)
        {
            return;
        }

        var x = FingerX[index];
        var width = FingerWidth[index];
        var y = 0.042;      // 掌指关节高度

        for (var s = 0; s < 3; s++)
        {
            var length = FingerLengths[s];

            // 关节：绕 X 轴弯曲；枢轴在指根，逐节向外偏移
            var rotation = new AxisAngleRotation3D(new Vector3D(1, 0, 0), 0);
            _joints.Add(rotation);

            var bone = Box(width, length * 0.86, width * 0.55, _fingerMaterial,
                new Point3D(0, y + length / 2, 0));

            var group = new Model3DGroup();
            group.Children.Add(bone);

            var transform = new Transform3DGroup();
            transform.Children.Add(new TranslateTransform3D(x, 0, 0));
            transform.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), FingerSpread[index]), new Point3D(x, y, 0)));
            transform.Children.Add(new RotateTransform3D(rotation, new Point3D(x, y, 0)));
            if (s > 0)
            {
                var offset = FingerLengths.Take(s).Sum();
                transform.Children.Add(new TranslateTransform3D(0, offset, 0));
            }

            group.Transform = transform;
            _handGroup.Children.Add(group);
        }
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

print("rewritten: PreviewPage (3D built in code)")

# 后端：空引用保护
b = CTL / "MainWindow.Backend.cs"
t = b.read_text(encoding="utf-8")
old = "        PreviewPageView.UpdateHand(_vm.RightFingers);"
if old in t:
    t = t.replace(old, "        PreviewPageView?.UpdateHand(_vm.RightFingers);", 1)
    b.write_text(t, encoding="utf-8")
    print("patched: PreviewPageView?.UpdateHand")
