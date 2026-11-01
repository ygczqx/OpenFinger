"""Replace the 2D hand preview with a simple 3D hand (Viewport3D + box phalanges)."""
from pathlib import Path

PAGES = Path(__file__).resolve().parents[1] / "src" / "OpenFinger.Control" / "Pages"

(PAGES / "PreviewPage.xaml").write_text('''<UserControl x:Class="OpenFinger.Control.Pages.PreviewPage"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:controls="clr-namespace:OpenFinger.Control.Controls"
             xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
             xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
             mc:Ignorable="d">
    <ScrollViewer VerticalScrollBarVisibility="Auto">
        <StackPanel Margin="40,36,40,36" MaxWidth="1080">
            <controls:PageHeader Title="预览" Description="3D 手部姿态预览：手掌与五指跟随设备输入实时运动。" />

            <Border Style="{StaticResource CardBorderStyle}" Padding="28">
                <StackPanel>
                    <TextBlock Text="右手"
                               FontSize="13"
                               FontWeight="SemiBold"
                               Foreground="{DynamicResource BrushSubText}"
                               HorizontalAlignment="Center"
                               Margin="0,0,0,14" />

                    <Viewport3D x:Name="HandViewport" Width="620" Height="420" HorizontalAlignment="Center">
                        <Viewport3D.Camera>
                            <PerspectiveCamera x:Name="HandCamera"
                                               Position="2.6, 3.2, 4.6"
                                               LookDirection="-2.6, -3.2, -4.6"
                                               UpDirection="0, 1, 0"
                                               FieldOfView="38" />
                        </Viewport3D.Camera>

                        <ModelVisual3D>
                            <ModelVisual3D.Content>
                                <Model3DGroup>
                                    <AmbientLight Color="#505A66" />
                                    <DirectionalLight Color="#C8D2DE" Direction="-0.5, -0.9, -0.7" />
                                    <DirectionalLight Color="#6E7A88" Direction="0.7, -0.3, 0.6" />
                                    <Model3DGroup x:Name="HandModel" />
                                </Model3DGroup>
                            </ModelVisual3D.Content>
                        </ModelVisual3D>
                    </Viewport3D>

                    <TextBlock x:Name="HintText"
                               Text="弯曲手指时，上方的手掌会实时跟随。"
                               FontSize="12"
                               Foreground="{DynamicResource BrushSubText}"
                               HorizontalAlignment="Center"
                               Margin="0,14,0,0" />
                </StackPanel>
            </Border>
        </StackPanel>
    </ScrollViewer>
</UserControl>
''', encoding="utf-8")

(PAGES / "PreviewPage.xaml.cs").write_text('''using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace OpenFinger.Control.Pages;

/// <summary>
/// 3D 手部预览：手掌 + 五指（每指三段方块），弯曲度驱动各关节的旋转角度。
/// 数据取自主 ViewModel 的 RightFingers（与校准页同一份）。
/// </summary>
public partial class PreviewPage : UserControl
{
    private const double PalmWidth = 0.95;
    private const double PalmHeight = 0.16;
    private const double PalmDepth = 1.05;

    // 手指根部的 X 位置（相对手掌中心）与每段长度
    private static readonly double[] FingerX = { -0.42, -0.22, 0.0, 0.22, 0.42 };
    private static readonly double[] FingerLength = { 0.22, 0.26, 0.28, 0.24, 0.19 };
    private static readonly double[] FingerWidth = { 0.17, 0.16, 0.16, 0.15, 0.13 };
    private static readonly double[] BaseSpread = { -38, -9, 0, 9, 22 }; // 度，绕 Z 轴外张

    private readonly List<RotateTransform3D> _jointRotations = new();
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) };

    private Material _fingerMaterial = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x4C, 0x8D, 0xFF)));
    private Material _palmMaterial = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x35, 0x44, 0x58)));

    public PreviewPage()
    {
        InitializeComponent();
        Loaded += (_, _) => { BuildHand(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
        _timer.Tick += (_, _) => Refresh();
    }

    private void BuildHand()
    {
        if (TryFindResource("BrushPrimary") is Brush primary)
        {
            _fingerMaterial = new DiffuseMaterial(primary);
        }

        if (TryFindResource("BrushPanelAlt") is Brush panel)
        {
            _palmMaterial = new DiffuseMaterial(panel);
        }

        var hand = new Model3DGroup();
        hand.Children.Add(Box(PalmWidth, PalmHeight, PalmDepth, _palmMaterial, new Vector3D(0, 0, 0)));

        _jointRotations.Clear();
        for (var i = 0; i < 5; i++)
        {
            BuildFinger(hand, i);
        }

        HandModel.Children.Clear();
        HandModel.Children.Add(hand);
    }

    private void BuildFinger(Model3DGroup hand, int index)
    {
        var x = FingerX[index];
        var width = FingerWidth[index];
        var length = FingerLength[index];
        var rootY = 0.02;
        var rootZ = -PalmDepth / 2 + 0.02;

        // 指根：先绕 Z 轴外张，再逐段绕 X 轴弯曲
        var spread = new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), BaseSpread[index]),
            new Point3D(x, rootY, rootZ));

        Model3DGroup? parent = null;
        var offset = 0.0;
        for (var segment = 0; segment < 3; segment++)
        {
            var segmentLength = length * (segment == 0 ? 0.45 : 0.32);
            var curl = new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), 0),
                new Point3D(x, rootY, rootZ - offset));
            _jointRotations.Add(curl);

            var box = Box(width * (1 - segment * 0.12), segmentLength * 0.7, segmentLength,
                _fingerMaterial, new Vector3D(0, 0, 0));

            var group = new Model3DGroup();
            group.Children.Add(box);

            var transforms = new Transform3DGroup();
            transforms.Children.Add(spread);
            transforms.Children.Add(curl);
            if (parent is not null)
            {
                var parentTransform = new TranslateTransform3D(0, 0, -offset);
                transforms.Children.Add(parentTransform);
            }

            group.Transform = transforms;

            hand.Children.Add(group);
            parent = group;
            offset += segmentLength;
        }
    }

    private void Refresh()
    {
        var vm = DataContext as OpenFinger.Control.MainVm
            ?? Window.GetWindow(this)?.DataContext as OpenFinger.Control.MainVm;
        var fingers = vm?.RightFingers;
        if (fingers is null || fingers.Count < 5)
        {
            return;
        }

        for (var finger = 0; finger < 5; finger++)
        {
            var bend = Math.Clamp(fingers[finger].Bend, 0, 1);
            for (var segment = 0; segment < 3; segment++)
            {
                var rotation = _jointRotations[finger * 3 + segment];
                var angle = segment == 0 ? bend * 35 : bend * 55;
                if (rotation.Rotation is AxisAngleRotation3D axis)
                {
                    axis.Angle = angle;
                }
            }
        }
    }

    private static GeometryModel3D Box(double width, double height, double depth, Material material, Vector3D center)
    {
        var halfW = width / 2;
        var halfH = height / 2;
        var halfD = depth / 2;

        var mesh = new MeshGeometry3D();
        var positions = new Point3DCollection();
        var indices = new Int32Collection();

        void Quad(Point3D a, Point3D b, Point3D c, Point3D d, Vector3D normal)
        {
            var baseIndex = positions.Count;
            positions.Add(a);
            positions.Add(b);
            positions.Add(c);
            positions.Add(d);
            var n = normal;
            for (var i = 0; i < 4; i++)
            {
                mesh.Normals.Add(n);
            }

            indices.Add(baseIndex);
            indices.Add(baseIndex + 1);
            indices.Add(baseIndex + 2);
            indices.Add(baseIndex);
            indices.Add(baseIndex + 2);
            indices.Add(baseIndex + 3);
        }

        var x0 = center.X - halfW; var x1 = center.X + halfW;
        var y0 = center.Y - halfH; var y1 = center.Y + halfH;
        var z0 = center.Z - halfD; var z1 = center.Z + halfD;

        Quad(new Point3D(x0, y1, z0), new Point3D(x1, y1, z0), new Point3D(x1, y1, z1), new Point3D(x0, y1, z1), new Vector3D(0, 1, 0));
        Quad(new Point3D(x0, y0, z1), new Point3D(x1, y0, z1), new Point3D(x1, y0, z0), new Point3D(x0, y0, z0), new Vector3D(0, -1, 0));
        Quad(new Point3D(x1, y0, z0), new Point3D(x1, y1, z0), new Point3D(x0, y1, z0), new Point3D(x0, y0, z0), new Vector3D(0, 0, -1));
        Quad(new Point3D(x0, y0, z1), new Point3D(x0, y1, z1), new Point3D(x1, y1, z1), new Point3D(x1, y0, z1), new Vector3D(0, 0, 1));
        Quad(new Point3D(x0, y0, z0), new Point3D(x0, y1, z0), new Point3D(x0, y1, z1), new Point3D(x0, y0, z1), new Vector3D(-1, 0, 0));
        Quad(new Point3D(x1, y0, z1), new Point3D(x1, y1, z1), new Point3D(x1, y1, z0), new Point3D(x1, y0, z0), new Vector3D(1, 0, 0));

        mesh.Positions = positions;
        mesh.TriangleIndices = indices;
        return new GeometryModel3D(mesh, material);
    }
}
''', encoding="utf-8")
print("rewritten: PreviewPage (3D)")
