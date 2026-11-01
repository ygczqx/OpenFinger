"""Add a "预览" page between 校准与设置 and 手势 that renders a live 2D hand."""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CTL = ROOT / "src" / "OpenFinger.Control"
PAGES = CTL / "Pages"

# ---------- 1) the page ----------
(PAGES / "PreviewPage.xaml").write_text('''<UserControl x:Class="OpenFinger.Control.Pages.PreviewPage"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:controls="clr-namespace:OpenFinger.Control.Controls"
             xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
             xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
             mc:Ignorable="d">
    <ScrollViewer VerticalScrollBarVisibility="Auto">
        <StackPanel Margin="40,36,40,36" MaxWidth="1080">
            <controls:PageHeader Title="预览" Description="实时手部姿态预览：手掌与五指跟随设备输入。" />

            <Border Style="{StaticResource CardBorderStyle}" Padding="28">
                <StackPanel>
                    <TextBlock Text="右手"
                               FontSize="13"
                               FontWeight="SemiBold"
                               Foreground="{DynamicResource BrushSubText}"
                               HorizontalAlignment="Center"
                               Margin="0,0,0,18" />

                    <Canvas x:Name="HandCanvas" Width="520" Height="380" HorizontalAlignment="Center">
                        <!-- 手掌 -->
                        <Path x:Name="PalmShape"
                              Fill="{DynamicResource BrushPanelAlt}"
                              Stroke="{DynamicResource BrushBorder}"
                              StrokeThickness="1.5" />
                        <Path x:Name="PalmInner"
                              Fill="{DynamicResource BrushPanel}"
                              Stroke="{DynamicResource BrushBorder}"
                              StrokeThickness="1" />

                        <!-- 五指（每指两段） -->
                        <Polyline x:Name="ThumbLine"  Stroke="{DynamicResource BrushPrimary}" StrokeThickness="9" StrokeLineJoin="Round" StrokeStartLineCap="Round" StrokeEndLineCap="Round" />
                        <Polyline x:Name="IndexLine"  Stroke="{DynamicResource BrushPrimary}" StrokeThickness="8" StrokeLineJoin="Round" StrokeStartLineCap="Round" StrokeEndLineCap="Round" />
                        <Polyline x:Name="MiddleLine" Stroke="{DynamicResource BrushPrimary}" StrokeThickness="8" StrokeLineJoin="Round" StrokeStartLineCap="Round" StrokeEndLineCap="Round" />
                        <Polyline x:Name="RingLine"   Stroke="{DynamicResource BrushPrimary}" StrokeThickness="8" StrokeLineJoin="Round" StrokeStartLineCap="Round" StrokeEndLineCap="Round" />
                        <Polyline x:Name="PinkyLine"  Stroke="{DynamicResource BrushPrimary}" StrokeThickness="7" StrokeLineJoin="Round" StrokeStartLineCap="Round" StrokeEndLineCap="Round" />
                    </Canvas>

                    <TextBlock x:Name="HintText"
                               Text="弯曲手指时，上方的手掌会实时跟随。"
                               FontSize="12"
                               Foreground="{DynamicResource BrushSubText}"
                               HorizontalAlignment="Center"
                               Margin="0,16,0,0" />
                </StackPanel>
            </Border>
        </StackPanel>
    </ScrollViewer>
</UserControl>
''', encoding="utf-8")

(PAGES / "PreviewPage.xaml.cs").write_text('''using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace OpenFinger.Control.Pages;

/// <summary>
/// 实时手部预览：把一个 2D 手掌画在 Canvas 上，五指角度跟随设备上报的弯曲度。
/// 数据直接取自主窗口的 ViewModel（手指 Value 0..1），不额外依赖驱动。
/// </summary>
public partial class PreviewPage : UserControl
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) };

    public PreviewPage()
    {
        InitializeComponent();
        DrawPalm();
        Loaded += (_, _) => _timer.Start();
        Unloaded += (_, _) => _timer.Stop();
        _timer.Tick += (_, _) => Refresh();
    }

    private void DrawPalm()
    {
        // 手掌：一个略带圆角的梯形
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(200, 360), true, true);
            ctx.LineTo(new Point(160, 250), true, false);
            ctx.LineTo(new Point(170, 200), true, false);
            ctx.LineTo(new Point(350, 200), true, false);
            ctx.LineTo(new Point(360, 260), true, false);
            ctx.LineTo(new Point(320, 360), true, false);
        }

        geometry.Freeze();
        PalmShape.Data = geometry;

        var inner = new StreamGeometry();
        using (var ctx = inner.Open())
        {
            ctx.BeginFigure(new Point(215, 345), true, true);
            ctx.LineTo(new Point(190, 260), true, false);
            ctx.LineTo(new Point(198, 218), true, false);
            ctx.LineTo(new Point(322, 218), true, false);
            ctx.LineTo(new Point(332, 265), true, false);
            ctx.LineTo(new Point(305, 345), true, false);
        }

        inner.Freeze();
        PalmInner.Data = inner;
    }

    private void Refresh()
    {
        if (DataContext is not MainWindow owner)
        {
            return;
        }

        var fingers = owner.ViewModel?.Hands?.Right?.Fingers;
        if (fingers is null)
        {
            return;
        }

        // 指根坐标（手掌上沿）与各指长度
        DrawFinger(ThumbLine, new Point(186, 232), 62, fingers.Thumb?.Value ?? 0, -55, 58);
        DrawFinger(IndexLine, new Point(226, 204), 78, fingers.Index?.Value ?? 0, -8, 52);
        DrawFinger(MiddleLine, new Point(268, 198), 86, fingers.Middle?.Value ?? 0, 0, 56);
        DrawFinger(RingLine, new Point(308, 202), 78, fingers.Ring?.Value ?? 0, 8, 52);
        DrawFinger(PinkyLine, new Point(340, 214), 62, fingers.Pinky?.Value ?? 0, 16, 46);

        HintText.Text = "弯曲手指时，上方的手掌会实时跟随。";
    }

    /// <summary>
    /// 用两段折线画一根手指：第一节按 baseAngle+curl 偏转，第二节继续叠加。
    /// </summary>
    private static void DrawFinger(Polyline line, Point root, double firstLength, double bend, double baseAngle, double secondLength)
    {
        var clamped = Math.Clamp(bend, 0, 1);
        var angle1 = baseAngle + clamped * 42;
        var angle2 = angle1 + clamped * 62;

        var joint = new Point(
            root.X + Math.Sin(angle1 * Math.PI / 180) * firstLength,
            root.Y - Math.Cos(angle1 * Math.PI / 180) * firstLength);

        var tip = new Point(
            joint.X + Math.Sin(angle2 * Math.PI / 180) * secondLength,
            joint.Y - Math.Cos(angle2 * Math.PI / 180) * secondLength);

        line.Points = new PointCollection { root, joint, tip };
    }
}
''', encoding="utf-8")
print("created: PreviewPage")

# ---------- 2) nav button ----------
xaml = CTL / "MainWindow.xaml"
t = xaml.read_text(encoding="utf-8")
old = '                <Button x:Name="GestureTabButton" Style="{StaticResource NavButtonStyle}" Click="OnGestureTabClick" Content="手势" />'
new = ('                <Button x:Name="PreviewTabButton" Style="{StaticResource NavButtonStyle}" Click="OnPreviewTabClick" Content="预览" />\n'
       + old)
if t.count(old) != 1:
    raise SystemExit("nav anchor count=" + str(t.count(old)))
xaml.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: MainWindow.xaml (导航按钮)")

# ---------- 3) page instance in the content host ----------
t = xaml.read_text(encoding="utf-8")
old = '        <pages:GesturePage x:Name="GesturePageView"'
if t.count(old) != 1:
    raise SystemExit("page anchor count=" + str(t.count(old)))
t = t.replace(old, '        <pages:PreviewPage x:Name="PreviewPageView" Visibility="Collapsed" />\n' + old, 1)
xaml.write_text(t, encoding="utf-8")
print("patched: MainWindow.xaml (PreviewPageView)")

# ---------- 4) navigation code ----------
cs = CTL / "MainWindow.xaml.cs"
t = cs.read_text(encoding="utf-8")
old = "    private void OnGestureTabClick(object sender, RoutedEventArgs e)"
new = ('''    private void OnPreviewTabClick(object sender, RoutedEventArgs e)
    {
        NavigateToPreview();
    }

    public void NavigateToPreview()
    {
        ShowPage(PreviewPageView, PreviewTabButton);
    }

''' + old)
if t.count(old) != 1:
    raise SystemExit("cs anchor count=" + str(t.count(old)))
cs.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: MainWindow.xaml.cs (OnPreviewTabClick/NavigateToPreview)")
print("done")
