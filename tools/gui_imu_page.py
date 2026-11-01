from pathlib import Path

CTL = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control"

# ---------- IMU 页面：数值 + 条形指示 ----------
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
                                Description="BMI160 实时数据（加速度 ±2g / 角速度 ±2000°/s）。" />

            <Border Style="{StaticResource CardBorderStyle}" Padding="24" Margin="0,0,0,16">
                <StackPanel>
                    <DockPanel Margin="0,0,0,16">
                        <TextBlock x:Name="ImuStatusText"
                                   Text="等待数据…"
                                   Foreground="{DynamicResource BrushSubText}"
                                   FontSize="12.5"
                                   VerticalAlignment="Center" />
                        <TextBlock Text="状态"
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

(CTL / "Pages" / "ImuPage.xaml.cs").write_text('''using System.Windows.Controls;

namespace OpenFinger.Control.Pages;

/// <summary>IMU 页面：显示 BMI160 的加速度与角速度。</summary>
public partial class ImuPage : UserControl
{
    public ImuPage()
    {
        InitializeComponent();
    }

    /// <summary>
    /// 由主窗口周期调用。加速度单位 mg，角速度单位 0.001°/s，staleSeconds 为距上一帧的秒数。
    /// </summary>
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

        // 角速度内部是 0.001°/s，界面用 °/s 显示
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
