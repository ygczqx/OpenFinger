"""Rebuild the preview page as a VRChat-style hand skeleton (Wrist + 15 finger bones), driven live."""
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

                    <Viewport3D x:Name="HandViewport" Width="640" Height="440" HorizontalAlignment="Center">
                        <Viewport3D.Camera>
                            <PerspectiveCamera x:Name="HandCamera"
                                               Position="0.34, 0.30, 0.42"
                                               LookDirection="-0.34, -0.24, -0.42"
                                               UpDirection="0, 1, 0"
                                               FieldOfView="40" />
                        </Viewport3D.Camera>

                        <ModelVisual3D>
                            <ModelVisual3D.Content>
                                <Model3DGroup>
                                    <AmbientLight Color="#606A76" />
                                    <DirectionalLight Color="#D0DAE6" Direction="-0.4, -0.9, -0.6" />
                                    <DirectionalLight Color="#708090" Direction="0.6, -0.4, 0.7" />
                                    <Model3DGroup x:Name="HandModel" />
                                </Model3DGroup>
                            </ModelVisual3D.Content>
                        </ModelVisual3D>
                    </Viewport3D>

                    <TextBlock x:Name="HintText"
                               Text="弯曲手指时，骨架会实时跟随（近节 / 中节 / 远节 分别转动）。"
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
/// 拇指额外带一节 Metacarpal。每节用长方体表示，按传感器弯曲度绕关节旋转。
/// </summary>
public partial class PreviewPage : UserControl
{
    // 手指根部 X 位置（右手：小指在 +X 侧）、三段长度、宽度、基础外张角
    private static readonly double[] FingerX = { -0.030, -0.010, 0.010, 0.030, 0.050 };
    private static readonly double[] FingerLengths = { 0.026, 0.024, 0.022 };
    private static readonly double[] FingerWidth = { 0.014, 0.013, 0.012 };
    private static readonly double[] FingerSpread = { -12, -4, 0, 4, 10 };

    private readonly List<RotateTransform3D> _joints = new();
    private Material _fingerMaterial = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x5A, 0x8F, 0xD8)));
    private Material _stillMaterial = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x3A, 0x48, 0x5C)));

    public PreviewPage()
    {
        InitializeComponent();
        Loaded += (_, _) => BuildHand();
    }

    /// <summary>由主窗口周期调用：按右手五指弯曲度重建姿态。</summary>
    public void UpdateHand(IReadOnlyList<FingerRuntimeVm>? fingers)
    {
        if (fingers is null || fingers.Count < 5)
        {
            return;
        }

        if (_joints.Count < 15)
        {
            BuildHand();
            if (_joints.Count < 15)
            {
                return;
            }
        }

        for (var f = 0; f < 5; f++)
        {
            var bend = Math.Clamp(fingers[f].Bend, 0, 1);
            for (var s = 0; s < 3; s++)
            {
                // 近节小、中节大、远节中等，接近真实握拳分布
                var angle = s switch
                {
                    0 => bend * 35,
                    1 => bend * 60,
                    _ => bend * 45,
                };

                if (_joints[f * 3 + s].Rotation is AxisAngleRotation3D axis)
                {
                    axis.Angle = angle;
                }
            }
        }
    }

    private void BuildHand()
    {
        if (TryFindResource("BrushPrimary") is Brush primary)
        {
            _fingerMaterial = new DiffuseMaterial(primary);
        }

        if (TryFindResource("BrushPanelAlt") is Brush panel)
        {
            _stillMaterial = new DiffuseMaterial(panel);
        }

        var hand = new Model3DGroup();

        // Wrist + 手掌
        hand.Children.Add(Box(0.080, 0.022, 0.030, _stillMaterial, new Vector3D(0, 0.006, 0)));
        hand.Children.Add(Box(0.084, 0.016, 0.078, _stillMaterial, new Vector3D(0, 0.026, 0)));

        _joints.Clear();
        for (var f = 0; f < 5; f++)
        {
            BuildFinger(hand, f);
        }

        HandModel.Children.Clear();
        HandModel.Children.Add(hand);
    }

    private void BuildFinger(Model3DGroup hand, int index)
    {
        var x = FingerX[index];
        var width = FingerWidth[index];
        var y = 0.040;          // 掌指关节高度
        var z = 0.0;

        // 拇指：额外一节掌骨，向外侧倾斜
        var spreadAngle = index == 0 ? -55.0 : FingerSpread[index];

        var parent = new Transform3DGroup();
        parent.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), spreadAngle),
            new Point3D(x, y, z)));

        var offset = 0.0;
        for (var s = 0; s < 3; s++)
        {
            var length = FingerLengths[s];
            var curl = new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), 0),
                new Point3D(x, y, z - offset));
            _joints.Add(curl);

            var bone = Box(width, length * 0.85, width * 0.55, _fingerMaterial,
                new Vector3D(0, y + length / 2, -offset));

            var group = new Model3DGroup();
            group.Children.Add(bone);

            var transforms = new Transform3DGroup();
            transforms.Children.Add(curl);
            if (offset > 0)
            {
                transforms.Children.Add(new TranslateTransform3D(0, 0, -offset));
            }

            transforms.Children.Add(new TranslateTransform3D(x, 0, 0));
            group.Transform = transforms;

            hand.Children.Add(group);
            offset += length;
        }
    }

    private static GeometryModel3D Box(double width, double height, double depth, Material material, Vector3D center)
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
print("rewritten: PreviewPage（VRChat 骨架：Wrist + 15 指骨）")

# 主窗口周期推送
b = CTL / "MainWindow.Backend.cs"
t = b.read_text(encoding="utf-8")
anchor = '''        CalibrationPageView.UpdateButtonStates(
            GetPhysicalButtonFlags("left"),
            GetPhysicalButtonFlags("right"));
'''
if anchor not in t:
    raise SystemExit("backend anchor not found")
if "PreviewPageView.UpdateHand" not in t:
    t = t.replace(anchor, anchor + "        PreviewPageView.UpdateHand(_vm.RightFingers);\n", 1)
    b.write_text(t, encoding="utf-8")
    print("patched: FlushRuntimeUi -> PreviewPageView.UpdateHand")
