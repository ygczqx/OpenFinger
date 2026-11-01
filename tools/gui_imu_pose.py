from pathlib import Path

CTL = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control"

(CTL / "Pages" / "ImuPage.xaml").write_text('''<UserControl x:Class="OpenFinger.Control.Pages.ImuPage"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:controls="clr-namespace:OpenFinger.Control.Controls"
             xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
             xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
             mc:Ignorable="d"
             Background="{DynamicResource BrushBg}"
             Style="{StaticResource PageTransitionStyle}">
    <ScrollViewer VerticalScrollBarVisibility="Auto">
        <StackPanel Margin="40,36,40,36" MaxWidth="1080">
            <controls:PageHeader x:Name="ImuHeader"
                                Title="IMU"
                                Description="BMI160 实时数据：加速度（±2g）、角速度（±2000°/s）与融合后的姿态。" />

            <!-- 姿态（四元数） -->
            <Border Style="{StaticResource CardBorderStyle}" Padding="24" Margin="0,0,0,16">
                <StackPanel>
                    <Grid Margin="0,0,0,12">
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="*" />
                            <ColumnDefinition Width="Auto" />
                        </Grid.ColumnDefinitions>
                        <TextBlock Text="姿态（互补滤波）" Style="{StaticResource SectionTitleStyle}" Margin="0" />
                        <TextBlock x:Name="QuatStatusText"
                                   Grid.Column="1"
                                   Text="等待数据…"
                                   Foreground="{DynamicResource BrushSubText}"
                                   FontSize="12.5"
                                   VerticalAlignment="Center" />
                    </Grid>

                    <Grid>
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="Auto" />
                            <ColumnDefinition Width="24" />
                            <ColumnDefinition Width="*" />
                        </Grid.ColumnDefinitions>

                        <Viewport3D x:Name="PoseViewport" Grid.Column="0" Width="240" Height="240" />

                        <StackPanel Grid.Column="2" VerticalAlignment="Center">
                            <Grid Margin="0,0,0,10">
                                <Grid.ColumnDefinitions>
                                    <ColumnDefinition Width="70" />
                                    <ColumnDefinition Width="*" />
                                </Grid.ColumnDefinitions>
                                <Grid.RowDefinitions>
                                    <RowDefinition Height="Auto" />
                                    <RowDefinition Height="Auto" />
                                    <RowDefinition Height="Auto" />
                                </Grid.RowDefinitions>

                                <TextBlock Grid.Row="0" Grid.Column="0" Text="Roll" Style="{StaticResource InputLabelStyle}" />
                                <TextBlock x:Name="RollText" Grid.Row="0" Grid.Column="1" Text="-" Foreground="{DynamicResource BrushText}" FontSize="14" HorizontalAlignment="Right" />

                                <TextBlock Grid.Row="1" Grid.Column="0" Text="Pitch" Style="{StaticResource InputLabelStyle}" />
                                <TextBlock x:Name="PitchText" Grid.Row="1" Grid.Column="1" Text="-" Foreground="{DynamicResource BrushText}" FontSize="14" HorizontalAlignment="Right" />

                                <TextBlock Grid.Row="2" Grid.Column="0" Text="Yaw" Style="{StaticResource InputLabelStyle}" />
                                <TextBlock x:Name="YawText" Grid.Row="2" Grid.Column="1" Text="-" Foreground="{DynamicResource BrushText}" FontSize="14" HorizontalAlignment="Right" />
                            </Grid>

                            <TextBlock x:Name="QuatText"
                                       Text="q = (1.0000, 0.0000, 0.0000, 0.0000)"
                                       Foreground="{DynamicResource BrushSubText}"
                                       FontSize="12.5"
                                       TextWrapping="Wrap" />
                        </StackPanel>
                    </Grid>
                </StackPanel>
            </Border>

            <!-- 原始数据 -->
            <Border Style="{StaticResource CardBorderStyle}" Padding="24">
                <StackPanel>
                    <DockPanel Margin="0,0,0,16">
                        <TextBlock x:Name="ImuStatusText"
                                   Text="等待数据…"
                                   Foreground="{DynamicResource BrushSubText}"
                                   FontSize="12.5"
                                   VerticalAlignment="Center" />
                        <TextBlock Text="原始数据"
                                   DockPanel.Dock="Right"
                                   Foreground="{DynamicResource BrushSubText}"
                                   FontSize="12.5"
                                   VerticalAlignment="Center"
                                   Margin="12,0,0,0" />
                    </DockPanel>

                    <TextBlock Text="加速度（mg）" Style="{StaticResource SectionTitleStyle}" Margin="0,0,0,12" />
                    <Grid Margin="0,0,0,18">
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="44" />
                            <ColumnDefinition Width="*" />
                            <ColumnDefinition Width="96" />
                        </Grid.ColumnDefinitions>
                        <Grid.RowDefinitions>
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="Auto" />
                        </Grid.RowDefinitions>

                        <TextBlock Grid.Row="0" Grid.Column="0" Text="X" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ProgressBar x:Name="AccelXBar" Grid.Row="0" Grid.Column="1" Height="10" Minimum="-2000" Maximum="2000" Value="0" Margin="0,0,12,0" VerticalAlignment="Center" />
                        <TextBlock x:Name="AccelXText" Grid.Row="0" Grid.Column="2" Text="0" Foreground="{DynamicResource BrushText}" FontSize="13" VerticalAlignment="Center" HorizontalAlignment="Right" />

                        <TextBlock Grid.Row="1" Grid.Column="0" Text="Y" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ProgressBar x:Name="AccelYBar" Grid.Row="1" Grid.Column="1" Height="10" Minimum="-2000" Maximum="2000" Value="0" Margin="0,4,12,4" VerticalAlignment="Center" />
                        <TextBlock x:Name="AccelYText" Grid.Row="1" Grid.Column="2" Text="0" Foreground="{DynamicResource BrushText}" FontSize="13" VerticalAlignment="Center" HorizontalAlignment="Right" />

                        <TextBlock Grid.Row="2" Grid.Column="0" Text="Z" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ProgressBar x:Name="AccelZBar" Grid.Row="2" Grid.Column="1" Height="10" Minimum="-2000" Maximum="2000" Value="0" VerticalAlignment="Center" />
                        <TextBlock x:Name="AccelZText" Grid.Row="2" Grid.Column="2" Text="0" Foreground="{DynamicResource BrushText}" FontSize="13" VerticalAlignment="Center" HorizontalAlignment="Right" />
                    </Grid>

                    <TextBlock Text="角速度（°/s）" Style="{StaticResource SectionTitleStyle}" Margin="0,0,0,12" />
                    <Grid>
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="44" />
                            <ColumnDefinition Width="*" />
                            <ColumnDefinition Width="96" />
                        </Grid.ColumnDefinitions>
                        <Grid.RowDefinitions>
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="Auto" />
                        </Grid.RowDefinitions>

                        <TextBlock Grid.Row="0" Grid.Column="0" Text="X" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ProgressBar x:Name="GyroXBar" Grid.Row="0" Grid.Column="1" Height="10" Minimum="-2000" Maximum="2000" Value="0" Margin="0,0,12,0" VerticalAlignment="Center" />
                        <TextBlock x:Name="GyroXText" Grid.Row="0" Grid.Column="2" Text="0" Foreground="{DynamicResource BrushText}" FontSize="13" VerticalAlignment="Center" HorizontalAlignment="Right" />

                        <TextBlock Grid.Row="1" Grid.Column="0" Text="Y" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ProgressBar x:Name="GyroYBar" Grid.Row="1" Grid.Column="1" Height="10" Minimum="-2000" Maximum="2000" Value="0" Margin="0,4,12,4" VerticalAlignment="Center" />
                        <TextBlock x:Name="GyroYText" Grid.Row="1" Grid.Column="2" Text="0" Foreground="{DynamicResource BrushText}" FontSize="13" VerticalAlignment="Center" HorizontalAlignment="Right" />

                        <TextBlock Grid.Row="2" Grid.Column="0" Text="Z" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ProgressBar x:Name="GyroZBar" Grid.Row="2" Grid.Column="1" Height="10" Minimum="-2000" Maximum="2000" Value="0" VerticalAlignment="Center" />
                        <TextBlock x:Name="GyroZText" Grid.Row="2" Grid.Column="2" Text="0" Foreground="{DynamicResource BrushText}" FontSize="13" VerticalAlignment="Center" HorizontalAlignment="Right" />
                    </Grid>
                </StackPanel>
            </Border>
        </StackPanel>
    </ScrollViewer>
</UserControl>
''', encoding="utf-8")
print("rewritten: ImuPage.xaml")

(CTL / "Pages" / "ImuPage.xaml.cs").write_text('''using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Color = System.Windows.Media.Color;

namespace OpenFinger.Control.Pages;

/// <summary>IMU 页面：加速度 / 角速度原始值 + 融合后的姿态（3D 立方体 + 欧拉角）。</summary>
public partial class ImuPage : UserControl
{
    private readonly QuaternionRotation3D _poseRotation = new(new Quaternion(1, 0, 0, 0));
    private bool _poseBuilt;

    public ImuPage()
    {
        InitializeComponent();
        Loaded += (_, _) => EnsurePoseBuilt();
    }

    // ---------------- 姿态 ----------------
    public void UpdateQuat(double w, double x, double y, double z, bool seen, double staleSeconds)
    {
        if (QuatStatusText is null)
        {
            return;
        }

        EnsurePoseBuilt();

        if (!seen || staleSeconds > 2.0)
        {
            QuatStatusText.Text = "没有收到姿态数据（需 IMU 固件 0.1.0 及以上）";
            return;
        }

        QuatStatusText.Text = $"数据正常（{staleSeconds * 1000:0} ms 前更新）";

        // WPF 的 Quaternion 顺序是 (w, x, y, z)
        var q = new Quaternion(w, x, y, z);
        if (q.LengthSquared < 1e-9)
        {
            return;
        }

        q.Normalize();
        _poseRotation.Quaternion = q;

        var (roll, pitch, yaw) = ToEuler(q);
        RollText.Text = $"{roll,7:0.0}°";
        PitchText.Text = $"{pitch,7:0.0}°";
        YawText.Text = $"{yaw,7:0.0}°";
        QuatText.Text = $"q = ({q.W:0.0000}, {q.X:0.0000}, {q.Y:0.0000}, {q.Z:0.0000})";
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

    private void EnsurePoseBuilt()
    {
        if (_poseBuilt || PoseViewport is null)
        {
            return;
        }

        _poseBuilt = true;

        PoseViewport.Camera = new PerspectiveCamera(
            new Point3D(0.85, 0.65, 0.95),
            new Vector3D(-0.85, -0.6, -0.95),
            new Vector3D(0, 1, 0),
            45);

        var root = new Model3DGroup();
        root.Children.Add(new AmbientLight(Color.FromRgb(0x70, 0x7A, 0x86)));
        root.Children.Add(new DirectionalLight(Color.FromRgb(0xE0, 0xEA, 0xF6), new Vector3D(-0.5, -0.9, -0.7)));
        root.Children.Add(new DirectionalLight(Color.FromRgb(0x60, 0x70, 0x80), new Vector3D(0.7, 0.3, 0.6)));

        var cube = new Model3DGroup();
        cube.Transform = new RotateTransform3D(_poseRotation);

        // 六个面用不同颜色，方便分辨朝向
        cube.Children.Add(Face(new Point3D(0, 0, 1), new Vector3D(0, 0, 1), Color.FromRgb(0x4C, 0x8B, 0xD8)));   // +Z 蓝
        cube.Children.Add(Face(new Point3D(0, 0, -1), new Vector3D(0, 0, -1), Color.FromRgb(0x2F, 0x4B, 0x6B)));  // -Z 深蓝
        cube.Children.Add(Face(new Point3D(1, 0, 0), new Vector3D(1, 0, 0), Color.FromRgb(0xD8, 0x6A, 0x4C)));   // +X 橙
        cube.Children.Add(Face(new Point3D(-1, 0, 0), new Vector3D(-1, 0, 0), Color.FromRgb(0x7A, 0x3C, 0x2B))); // -X 深橙
        cube.Children.Add(Face(new Point3D(0, 1, 0), new Vector3D(0, 1, 0), Color.FromRgb(0x62, 0xC0, 0x7A)));   // +Y 绿
        cube.Children.Add(Face(new Point3D(0, -1, 0), new Vector3D(0, -1, 0), Color.FromRgb(0x33, 0x6B, 0x44))); // -Y 深绿

        root.Children.Add(cube);
        PoseViewport.Children.Add(new ModelVisual3D { Content = root });
    }

    private static GeometryModel3D Face(Point3D normal, Vector3D dir, Color color)
    {
        const double h = 0.42;
        var n = dir;
        var u = Math.Abs(n.Y) > 0.9 ? new Vector3D(1, 0, 0) : new Vector3D(0, 1, 0);
        var v = Vector3D.CrossProduct(n, u);
        u = Vector3D.CrossProduct(v, n);

        var center = new Point3D(n.X * h, n.Y * h, n.Z * h);
        var p0 = center + u * h + v * h;
        var p1 = center - u * h + v * h;
        var p2 = center - u * h - v * h;
        var p3 = center + u * h - v * h;

        var mesh = new MeshGeometry3D
        {
            Positions = new Point3DCollection { p0, p1, p2, p3 },
            TriangleIndices = new Int32Collection { 0, 1, 2, 0, 2, 3 },
            Normals = new Vector3DCollection { n, n, n, n },
        };

        var material = new DiffuseMaterial(new SolidColorBrush(color));
        return new GeometryModel3D(mesh, material);
    }

    // ---------------- 原始数据 ----------------
    public void UpdateImu(int axMg, int ayMg, int azMg, int gxMdps, int gyMdps, int gzMdps, double staleSeconds)
    {
        if (AccelXText is null)
        {
            return;
        }

        if (staleSeconds > 2.0)
        {
            ImuStatusText.Text = "没有收到 IMU 数据（检查固件是否为 IMU 版本、以及 SDA/SCL 接线）";
            return;
        }

        ImuStatusText.Text = $"数据正常（{staleSeconds * 1000:0} ms 前更新）";

        AccelXText.Text = $"{axMg}";
        AccelYText.Text = $"{ayMg}";
        AccelZText.Text = $"{azMg}";
        AccelXBar.Value = Clamp(axMg, -2000, 2000);
        AccelYBar.Value = Clamp(ayMg, -2000, 2000);
        AccelZBar.Value = Clamp(azMg, -2000, 2000);

        var gx = gxMdps / 1000.0;
        var gy = gyMdps / 1000.0;
        var gz = gzMdps / 1000.0;
        GyroXText.Text = $"{gx:0.0}";
        GyroYText.Text = $"{gy:0.0}";
        GyroZText.Text = $"{gz:0.0}";
        GyroXBar.Value = Clamp(gx, -2000, 2000);
        GyroYBar.Value = Clamp(gy, -2000, 2000);
        GyroZBar.Value = Clamp(gz, -2000, 2000);
    }

    private static double Clamp(double value, double min, double max) =>
        value < min ? min : value > max ? max : value;
}
''', encoding="utf-8")
print("rewritten: ImuPage.xaml.cs")
