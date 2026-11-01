from pathlib import Path

CTL = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control"

(CTL / "ImuSetupDialog.xaml").write_text('''<Window x:Class="OpenFinger.Control.ImuSetupDialog"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="准备刷写 IMU 固件"
        Width="600"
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

            <Border Style="{StaticResource CardBorderStyle}" Margin="0,0,0,16">
                <StackPanel>
                    <TextBlock Text="本次刷写" Style="{StaticResource SectionTitleStyle}" Margin="0,0,0,14" />

                    <TextBlock Text="固件" Style="{StaticResource InputLabelStyle}" />
                    <TextBlock x:Name="PackageTextBlock" Text="-" FontSize="15" Foreground="{DynamicResource BrushText}" Margin="0,0,0,12" TextWrapping="Wrap" />

                    <TextBlock Text="串口" Style="{StaticResource InputLabelStyle}" />
                    <TextBlock x:Name="PortTextBlock" Text="-" FontSize="15" Foreground="{DynamicResource BrushText}" />
                </StackPanel>
            </Border>

            <Border Style="{StaticResource CardBorderStyle}" Margin="0,0,0,16">
                <StackPanel>
                    <TextBlock Text="总线" Style="{StaticResource SectionTitleStyle}" Margin="0,0,0,14" />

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

                    <Grid>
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
                </StackPanel>
            </Border>

            <Border Style="{StaticResource CardBorderStyle}">
                <StackPanel>
                    <TextBlock Text="IMU 分布（TCA9548A 通道）" Style="{StaticResource SectionTitleStyle}" Margin="0,0,0,14" />

                    <Grid Margin="0,0,0,12">
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="96" />
                            <ColumnDefinition Width="*" />
                        </Grid.ColumnDefinitions>
                        <Grid.RowDefinitions>
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="Auto" />
                        </Grid.RowDefinitions>

                        <TextBlock Grid.Row="0" Grid.Column="1" Text="通道" Foreground="{DynamicResource BrushSubText}" FontSize="12" Margin="0,0,0,8" />

                        <TextBlock Grid.Row="1" Grid.Column="0" Text="手背" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ComboBox x:Name="HandComboBox" Grid.Row="1" Grid.Column="1" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />

                        <TextBlock Grid.Row="2" Grid.Column="0" Text="拇指" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ComboBox x:Name="ThumbComboBox" Grid.Row="2" Grid.Column="1" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />

                        <TextBlock Grid.Row="3" Grid.Column="0" Text="食指" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ComboBox x:Name="IndexComboBox" Grid.Row="3" Grid.Column="1" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />

                        <TextBlock Grid.Row="4" Grid.Column="0" Text="中指" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ComboBox x:Name="MiddleComboBox" Grid.Row="4" Grid.Column="1" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />

                        <TextBlock Grid.Row="5" Grid.Column="0" Text="无名指" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ComboBox x:Name="RingComboBox" Grid.Row="5" Grid.Column="1" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />

                        <TextBlock Grid.Row="6" Grid.Column="0" Text="小指" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ComboBox x:Name="PinkyComboBox" Grid.Row="6" Grid.Column="1" Style="{StaticResource SelectInputStyle}" />
                    </Grid>

                    <TextBlock Text="每颗 BMI160 挂在 TCA9548A 的一个通道上；选“不使用”表示该位置没有传感器。默认手背=CH0，五指依次 CH1~CH5。"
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
print("rewritten: ImuSetupDialog.xaml")

(CTL / "ImuSetupDialog.xaml.cs").write_text('''using System.Windows;
using System.Windows.Controls;
using OpenFinger.Control.Core;

namespace OpenFinger.Control;

/// <summary>IMU 固件专用的刷写准备对话框：总线参数 + 6 路 IMU 的 TCA9548A 通道分配。</summary>
public partial class ImuSetupDialog : Window
{
    private readonly ComboBox[] _channelBoxes;

    public ImuSetupDialog(MainVm vm, string packageLabel)
    {
        InitializeComponent();

        _channelBoxes = new[] { HandComboBox, ThumbComboBox, IndexComboBox, MiddleComboBox, RingComboBox, PinkyComboBox };

        PackageTextBlock.Text = string.IsNullOrWhiteSpace(packageLabel) ? "未选择固件" : packageLabel;
        PortTextBlock.Text = string.IsNullOrWhiteSpace(vm.FirmwarePort) ? "未选择串口" : vm.FirmwarePort;

        var pins = Enumerable.Range(1, 13)
            .Select(p => new Option { Value = p.ToString(), Label = $"GPIO{p}" })
            .ToList();

        Bind(SdaComboBox, pins, vm.FirmwareImuSda >= 1 && vm.FirmwareImuSda <= 13 ? vm.FirmwareImuSda.ToString() : "6");
        Bind(SclComboBox, pins, vm.FirmwareImuScl >= 1 && vm.FirmwareImuScl <= 13 ? vm.FirmwareImuScl.ToString() : "11");

        var rates = new[] { 50, 100, 200 }
            .Select(r => new Option { Value = r.ToString(), Label = $"{r} Hz" })
            .ToList();
        Bind(RateComboBox, rates, vm.FirmwareImuHz is 50 or 100 or 200 ? vm.FirmwareImuHz.ToString() : "100");

        var maps = new List<Option>
        {
            new() { Value = "x,y,z", Label = "默认（X 右 / Y 前 / Z 上）" },
            new() { Value = "x,-z,y", Label = "Y 轴朝上（竖装）" },
            new() { Value = "x,z,-y", Label = "Y 轴朝下（倒装）" },
            new() { Value = "-x,y,z", Label = "X 轴反向" },
        };
        Bind(AxisMapComboBox, maps, string.IsNullOrWhiteSpace(vm.FirmwareImuMap) ? "x,y,z" : vm.FirmwareImuMap);

        // 通道选项：不使用 / CH0 ~ CH7
        var channels = new List<Option> { new() { Value = "-1", Label = "不使用" } };
        channels.AddRange(Enumerable.Range(0, 8).Select(i => new Option { Value = i.ToString(), Label = $"CH{i}" }));

        var current = ParseChannels(vm.FirmwareImuChannels);
        for (var i = 0; i < _channelBoxes.Length; i++)
        {
            Bind(_channelBoxes[i], channels, current[i].ToString());
        }
    }

    public int ImuSda => SelectedInt(SdaComboBox, 6);

    public int ImuScl => SelectedInt(SclComboBox, 11);

    public int ImuHz => SelectedInt(RateComboBox, 100);

    public string ImuMap => AxisMapComboBox.SelectedValue as string ?? "x,y,z";

    /// <summary>六个位置（手背 / 拇指 / 食指 / 中指 / 无名指 / 小指）对应的 TCA 通道，-1 表示不使用。</summary>
    public string ImuChannels => string.Join(",", _channelBoxes.Select(box => SelectedInt(box, -1)));

    private static void Bind(ComboBox box, IEnumerable<Option> options, string selected)
    {
        box.ItemsSource = options;
        box.DisplayMemberPath = "Label";
        box.SelectedValuePath = "Value";
        box.SelectedValue = selected;

        if (box.SelectedIndex < 0)
        {
            box.SelectedIndex = 0;
        }
    }

    private static int SelectedInt(ComboBox box, int fallback) =>
        box.SelectedValue is string text && int.TryParse(text, out var value) ? value : fallback;

    private static int[] ParseChannels(string? text)
    {
        var result = new[] { 0, 1, 2, 3, 4, 5 };
        if (string.IsNullOrWhiteSpace(text))
        {
            return result;
        }

        var parts = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var i = 0; i < result.Length && i < parts.Length; i++)
        {
            if (int.TryParse(parts[i], out var value) && value >= -1 && value <= 7)
            {
                result[i] = value;
            }
        }

        return result;
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnCancelClick(object sender, RoutedEventArgs e) => DialogResult = false;

    private sealed class Option
    {
        public string Value { get; init; } = string.Empty;
        public string Label { get; init; } = string.Empty;
    }
}
''', encoding="utf-8")
print("rewritten: ImuSetupDialog.xaml.cs")

# ---- VM 新增 FirmwareImuChannels ----
vm = CTL / "Core" / "ViewModels.cs"
t = vm.read_text(encoding="utf-8")
old = '    public string FirmwareImuMap { get; set; } = "x,y,z";'
if t.count(old) != 1:
    raise SystemExit("vm anchor count=" + str(t.count(old)))
t = t.replace(old, old + '\n    public string FirmwareImuChannels { get; set; } = "0,1,2,3,4,5";', 1)
vm.write_text(t, encoding="utf-8")
print("patched: VM FirmwareImuChannels")

# ---- Backend：保存通道 + 下发 imu_ch ----
b = CTL / "MainWindow.Backend.cs"
t = b.read_text(encoding="utf-8")
old = "            _vm.FirmwareImuMap = imuDialog.ImuMap;"
if t.count(old) != 1:
    raise SystemExit("backend anchor count=" + str(t.count(old)))
t = t.replace(old, old + "\n            _vm.FirmwareImuChannels = imuDialog.ImuChannels;", 1)

old2 = '''            $"OFADC_CFG imu_sda={_vm.FirmwareImuSda}&imu_scl={_vm.FirmwareImuScl}" +
            $"&imu_hz={_vm.FirmwareImuHz}&imu_map={_vm.FirmwareImuMap}";'''
new2 = '''            $"OFADC_CFG imu_sda={_vm.FirmwareImuSda}&imu_scl={_vm.FirmwareImuScl}" +
            $"&imu_hz={_vm.FirmwareImuHz}&imu_map={_vm.FirmwareImuMap}" +
            $"&imu_ch={_vm.FirmwareImuChannels}";'''
if t.count(old2) != 1:
    raise SystemExit("backend cmd anchor count=" + str(t.count(old2)))
t = t.replace(old2, new2, 1)

old3 = '''                $"IMU 配置已下发：SDA={_vm.FirmwareImuSda} SCL={_vm.FirmwareImuScl} " +
                $"{_vm.FirmwareImuHz}Hz 映射={_vm.FirmwareImuMap}");'''
new3 = '''                $"IMU 配置已下发：SDA={_vm.FirmwareImuSda} SCL={_vm.FirmwareImuScl} " +
                $"{_vm.FirmwareImuHz}Hz 映射={_vm.FirmwareImuMap} 通道={_vm.FirmwareImuChannels}");'''
if t.count(old3) != 1:
    raise SystemExit("backend log anchor count=" + str(t.count(old3)))
t = t.replace(old3, new3, 1)
b.write_text(t, encoding="utf-8")
print("patched: Backend 下发 imu_ch")
