from pathlib import Path

CTL = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control"

# ---------------- 1) 新的 IMU 专用对话框 ----------------
(CTL / "ImuSetupDialog.xaml").write_text('''<Window x:Class="OpenFinger.Control.ImuSetupDialog"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="准备刷写 IMU 固件"
        Width="560"
        SizeToContent="Height"
        WindowStartupLocation="CenterOwner"
        ResizeMode="NoResize"
        Background="{DynamicResource BrushBg}"
        Foreground="{DynamicResource BrushText}"
        TextOptions.TextFormattingMode="Display"
        TextOptions.TextRenderingMode="ClearType"
        TextOptions.TextHintingMode="Fixed">
    <Grid Margin="24" RenderOptions.ClearTypeHint="Enabled">
        <StackPanel>
            <TextBlock Text="准备刷写 IMU 固件" FontSize="24" FontWeight="Bold" Foreground="{DynamicResource BrushText}" />
            <TextBlock Text="IMU 固件只处理 BMI160 姿态，不含电位器、摇杆、按键和马达配置。"
                       Foreground="{DynamicResource BrushSubText}"
                       FontSize="13"
                       Margin="0,6,0,18"
                       TextWrapping="Wrap" />

            <Border Style="{StaticResource CardBorderStyle}" Margin="0,0,0,18">
                <StackPanel>
                    <TextBlock Text="本次刷写" Style="{StaticResource SectionTitleStyle}" Margin="0,0,0,14" />

                    <TextBlock Text="固件" Style="{StaticResource InputLabelStyle}" />
                    <TextBlock x:Name="PackageTextBlock" Text="-" FontSize="15" Foreground="{DynamicResource BrushText}" Margin="0,0,0,12" TextWrapping="Wrap" />

                    <TextBlock Text="串口" Style="{StaticResource InputLabelStyle}" />
                    <TextBlock x:Name="PortTextBlock" Text="-" FontSize="15" Foreground="{DynamicResource BrushText}" />
                </StackPanel>
            </Border>

            <Border Style="{StaticResource CardBorderStyle}">
                <StackPanel>
                    <TextBlock Text="IMU 连接" Style="{StaticResource SectionTitleStyle}" Margin="0,0,0,14" />

                    <Grid Margin="0,0,0,12">
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="*" />
                            <ColumnDefinition Width="16" />
                            <ColumnDefinition Width="*" />
                        </Grid.ColumnDefinitions>

                        <StackPanel Grid.Column="0">
                            <TextBlock Text="SDA GPIO" Style="{StaticResource InputLabelStyle}" />
                            <ComboBox x:Name="SdaComboBox" Style="{StaticResource SelectInputStyle}" />
                        </StackPanel>

                        <StackPanel Grid.Column="2">
                            <TextBlock Text="SCL GPIO" Style="{StaticResource InputLabelStyle}" />
                            <ComboBox x:Name="SclComboBox" Style="{StaticResource SelectInputStyle}" />
                        </StackPanel>
                    </Grid>

                    <Grid Margin="0,0,0,12">
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="*" />
                            <ColumnDefinition Width="16" />
                            <ColumnDefinition Width="*" />
                        </Grid.ColumnDefinitions>

                        <StackPanel Grid.Column="0">
                            <TextBlock Text="上报频率" Style="{StaticResource InputLabelStyle}" />
                            <ComboBox x:Name="RateComboBox" Style="{StaticResource SelectInputStyle}" />
                        </StackPanel>

                        <StackPanel Grid.Column="2">
                            <TextBlock Text="轴向映射" Style="{StaticResource InputLabelStyle}" />
                            <ComboBox x:Name="AxisMapComboBox" Style="{StaticResource SelectInputStyle}" />
                        </StackPanel>
                    </Grid>

                    <TextBlock Text="默认 SDA=GPIO6 / SCL=GPIO11。多颗传感器需要 TCA9548A 多路复用器，每个通道挂一颗 BMI160。"
                               Foreground="{DynamicResource BrushSubText}"
                               FontSize="12.5"
                               TextWrapping="Wrap" />
                </StackPanel>
            </Border>

            <StackPanel Orientation="Horizontal" HorizontalAlignment="Right" Margin="0,18,0,0">
                <Button Style="{StaticResource SecondaryButtonStyle}" Content="取消" MinWidth="96" Height="36" Margin="0,0,10,0" IsCancel="True" Click="OnCancelClick" />
                <Button Style="{StaticResource PrimaryButtonStyle}" Content="开始刷写" MinWidth="112" Height="36" IsDefault="True" Click="OnConfirmClick" />
            </StackPanel>
        </StackPanel>
    </Grid>
</Window>
''', encoding="utf-8")
print("created: ImuSetupDialog.xaml")

(CTL / "ImuSetupDialog.xaml.cs").write_text('''using System.Windows;
using OpenFinger.Control.Core;

namespace OpenFinger.Control;

/// <summary>IMU 固件专用的刷写准备对话框：只包含 IMU 相关的配置。</summary>
public partial class ImuSetupDialog : Window
{
    public ImuSetupDialog(MainVm vm, string packageLabel)
    {
        InitializeComponent();

        PackageTextBlock.Text = string.IsNullOrWhiteSpace(packageLabel) ? "未选择固件" : packageLabel;
        PortTextBlock.Text = string.IsNullOrWhiteSpace(vm.FirmwarePort) ? "未选择串口" : vm.FirmwarePort;

        var pins = Enumerable.Range(1, 13)
            .Select(p => new PinOption { Value = p, Label = $"GPIO{p}" })
            .ToList();

        SdaComboBox.ItemsSource = pins;
        SdaComboBox.DisplayMemberPath = "Label";
        SdaComboBox.SelectedValuePath = "Value";
        SdaComboBox.SelectedValue = vm.FirmwareImuSda >= 1 && vm.FirmwareImuSda <= 13 ? vm.FirmwareImuSda : 6;

        SclComboBox.ItemsSource = pins;
        SclComboBox.DisplayMemberPath = "Label";
        SclComboBox.SelectedValuePath = "Value";
        SclComboBox.SelectedValue = vm.FirmwareImuScl >= 1 && vm.FirmwareImuScl <= 13 ? vm.FirmwareImuScl : 11;

        RateComboBox.ItemsSource = new[] { 50, 100, 200 }.Select(r => new RateOption { Value = r, Label = $"{r} Hz" }).ToList();
        RateComboBox.DisplayMemberPath = "Label";
        RateComboBox.SelectedValuePath = "Value";
        RateComboBox.SelectedValue = vm.FirmwareImuHz is 50 or 100 or 200 ? vm.FirmwareImuHz : 100;

        AxisMapComboBox.ItemsSource = new[]
        {
            new AxisMapOption { Value = "x,y,z", Label = "默认（X 右 / Y 前 / Z 上）" },
            new AxisMapOption { Value = "x,-z,y", Label = "Y 轴朝上（竖装）" },
            new AxisMapOption { Value = "x,z,-y", Label = "Y 轴朝下（倒装）" },
            new AxisMapOption { Value = "-x,y,z", Label = "X 轴反向" },
        };
        AxisMapComboBox.DisplayMemberPath = "Label";
        AxisMapComboBox.SelectedValuePath = "Value";
        AxisMapComboBox.SelectedValue = string.IsNullOrWhiteSpace(vm.FirmwareImuMap) ? "x,y,z" : vm.FirmwareImuMap;
        if (AxisMapComboBox.SelectedIndex < 0)
        {
            AxisMapComboBox.SelectedIndex = 0;
        }
    }

    public int ImuSda => SdaComboBox.SelectedValue is int value ? value : 6;

    public int ImuScl => SclComboBox.SelectedValue is int value ? value : 11;

    public int ImuHz => RateComboBox.SelectedValue is int value ? value : 100;

    public string ImuMap => AxisMapComboBox.SelectedValue as string ?? "x,y,z";

    private void OnConfirmClick(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnCancelClick(object sender, RoutedEventArgs e) => DialogResult = false;

    private sealed class PinOption
    {
        public int Value { get; init; }
        public string Label { get; init; } = string.Empty;
    }

    private sealed class RateOption
    {
        public int Value { get; init; }
        public string Label { get; init; } = string.Empty;
    }

    private sealed class AxisMapOption
    {
        public string Value { get; init; } = string.Empty;
        public string Label { get; init; } = string.Empty;
    }
}
''', encoding="utf-8")
print("created: ImuSetupDialog.xaml.cs")

# ---------------- 2) VM 字段 ----------------
vm = CTL / "Core" / "ViewModels.cs"
t = vm.read_text(encoding="utf-8")
old = "    public int FirmwareHapticPulseMs { get; set; } = -1;"
if t.count(old) != 1:
    raise SystemExit("vm anchor count=" + str(t.count(old)))
t = t.replace(old, old + '''

    // IMU 固件刷写参数
    public int FirmwareImuSda { get; set; } = 6;
    public int FirmwareImuScl { get; set; } = 11;
    public int FirmwareImuHz { get; set; } = 100;
    public string FirmwareImuMap { get; set; } = "x,y,z";''', 1)
vm.write_text(t, encoding="utf-8")
print("patched: VM IMU 字段")
