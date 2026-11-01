from pathlib import Path

CTL = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control"

# ---------- 1) 新建 IMU 页面 ----------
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
            <controls:PageHeader Title="IMU" Description="查看手套的加速度计与陀螺仪数据。" />

            <Border Style="{StaticResource CardBorderStyle}" Padding="24" MinHeight="220">
                <TextBlock Text="IMU 数据尚未接入。"
                           Foreground="{DynamicResource BrushSubText}"
                           FontSize="13"
                           HorizontalAlignment="Center"
                           VerticalAlignment="Center" />
            </Border>
        </StackPanel>
    </ScrollViewer>
</UserControl>
''', encoding="utf-8")

(CTL / "Pages" / "ImuPage.xaml.cs").write_text('''using System.Windows.Controls;

namespace OpenFinger.Control.Pages;

/// <summary>IMU 页面（加速度计 / 陀螺仪数据展示）。</summary>
public partial class ImuPage : UserControl
{
    public ImuPage()
    {
        InitializeComponent();
    }
}
''', encoding="utf-8")
print("created: ImuPage.xaml / ImuPage.xaml.cs")

# ---------- 2) 主导航：按钮 + 页面实例 ----------
mw = CTL / "MainWindow.xaml"
t = mw.read_text(encoding="utf-8")

old_btn = '                    <Button x:Name="PreviewTabButton" Style="{StaticResource NavButtonStyle}" Click="OnPreviewTabClick" Content="预览" />'
new_btn = ('                    <Button x:Name="ImuTabButton" Style="{StaticResource NavButtonStyle}" Click="OnImuTabClick" Content="IMU" />\n'
           + old_btn)
if t.count(old_btn) != 1:
    raise SystemExit("nav button anchor count=" + str(t.count(old_btn)))
t = t.replace(old_btn, new_btn, 1)

old_pg = '                <pages:PreviewPage x:Name="PreviewPageView" Visibility="Collapsed" />'
new_pg = ('                <pages:ImuPage x:Name="ImuPageView" Visibility="Collapsed" />\n'
          + old_pg)
if t.count(old_pg) != 1:
    raise SystemExit("page anchor count=" + str(t.count(old_pg)))
t = t.replace(old_pg, new_pg, 1)
mw.write_text(t, encoding="utf-8")
print("patched: MainWindow.xaml 导航按钮 + 页面实例")

# ---------- 3) MainWindow.xaml.cs：导航方法 / 隐藏 / 高亮 ----------
cs = CTL / "MainWindow.xaml.cs"
t = cs.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


rep('''    private void OnPreviewTabClick(object sender, RoutedEventArgs e)''',
'''    private void OnImuTabClick(object sender, RoutedEventArgs e)
    {
        NavigateToImu();
    }

    public void NavigateToImu()
    {
        ShowPage(ImuPageView, ImuTabButton);
    }

    private void OnPreviewTabClick(object sender, RoutedEventArgs e)''',
    "导航方法")

rep('''        CalibrationPageView.Visibility = Visibility.Collapsed;
        PreviewPageView.Visibility = Visibility.Collapsed;''',
'''        CalibrationPageView.Visibility = Visibility.Collapsed;
        ImuPageView.Visibility = Visibility.Collapsed;
        PreviewPageView.Visibility = Visibility.Collapsed;''',
    "ShowPage 隐藏")

rep('''        CalibrationTabButton.Style = (Style)FindResource("NavButtonStyle");
        PreviewTabButton.Style = (Style)FindResource("NavButtonStyle");''',
'''        CalibrationTabButton.Style = (Style)FindResource("NavButtonStyle");
        ImuTabButton.Style = (Style)FindResource("NavButtonStyle");
        PreviewTabButton.Style = (Style)FindResource("NavButtonStyle");''',
    "ActivateButton 复位")
