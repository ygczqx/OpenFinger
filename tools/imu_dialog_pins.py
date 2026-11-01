from pathlib import Path

CTL = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control"

# ---------- 1) XAML：把"通道"列换成 SDA / SCL 引脚列 ----------
x = CTL / "ImuSetupDialog.xaml"
t = x.read_text(encoding="utf-8")

start = t.find('            <Border Style="{StaticResource CardBorderStyle}">')
end = t.find('            <StackPanel Orientation="Horizontal" HorizontalAlignment="Right"')
if start < 0 or end < 0 or end <= start:
    raise SystemExit("找不到 IMU 分布卡片")

card = '''            <Border Style="{StaticResource CardBorderStyle}">
                <StackPanel>
                    <TextBlock Text="IMU 引脚（每颗独占一组 I2C）" Style="{StaticResource SectionTitleStyle}" Margin="0,0,0,14" />

                    <Grid Margin="0,0,0,12">
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="96" />
                            <ColumnDefinition Width="*" />
                            <ColumnDefinition Width="14" />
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

                        <TextBlock Grid.Row="0" Grid.Column="1" Text="SDA" Foreground="{DynamicResource BrushSubText}" FontSize="12" Margin="0,0,0,8" />
                        <TextBlock Grid.Row="0" Grid.Column="3" Text="SCL" Foreground="{DynamicResource BrushSubText}" FontSize="12" Margin="0,0,0,8" />

                        <TextBlock Grid.Row="1" Grid.Column="0" Text="手背" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ComboBox x:Name="HandSdaComboBox" Grid.Row="1" Grid.Column="1" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />
                        <ComboBox x:Name="HandSclComboBox" Grid.Row="1" Grid.Column="3" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />

                        <TextBlock Grid.Row="2" Grid.Column="0" Text="拇指" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ComboBox x:Name="ThumbSdaComboBox" Grid.Row="2" Grid.Column="1" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />
                        <ComboBox x:Name="ThumbSclComboBox" Grid.Row="2" Grid.Column="3" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />

                        <TextBlock Grid.Row="3" Grid.Column="0" Text="食指" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ComboBox x:Name="IndexSdaComboBox" Grid.Row="3" Grid.Column="1" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />
                        <ComboBox x:Name="IndexSclComboBox" Grid.Row="3" Grid.Column="3" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />

                        <TextBlock Grid.Row="4" Grid.Column="0" Text="中指" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ComboBox x:Name="MiddleSdaComboBox" Grid.Row="4" Grid.Column="1" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />
                        <ComboBox x:Name="MiddleSclComboBox" Grid.Row="4" Grid.Column="3" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />

                        <TextBlock Grid.Row="5" Grid.Column="0" Text="无名指" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ComboBox x:Name="RingSdaComboBox" Grid.Row="5" Grid.Column="1" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />
                        <ComboBox x:Name="RingSclComboBox" Grid.Row="5" Grid.Column="3" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />

                        <TextBlock Grid.Row="6" Grid.Column="0" Text="小指" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ComboBox x:Name="PinkySdaComboBox" Grid.Row="6" Grid.Column="1" Style="{StaticResource SelectInputStyle}" />
                        <ComboBox x:Name="PinkySclComboBox" Grid.Row="6" Grid.Column="3" Style="{StaticResource SelectInputStyle}" />
                    </Grid>

                    <TextBlock Text="每颗 BMI160 独占一对 GPIO（软件 I2C），不需要多路复用器；选“不使用”表示该位置没有传感器。默认手背 GPIO1/2，五指依次 GPIOn/GPIOn+1。"
                               Foreground="{DynamicResource BrushSubText}"
                               FontSize="12.5"
                               TextWrapping="Wrap" />
                </StackPanel>
            </Border>

'''
t = t[:start] + card + t[end:]
x.write_text(t, encoding="utf-8")
print("rewritten: ImuSetupDialog.xaml 引脚表")

# ---------- 2) 代码后置 ----------
(CTL / "ImuSetupDialog.xaml.cs").write_text('''using System.Windows;
using System.Windows.Controls;
using OpenFinger.Control.Core;

namespace OpenFinger.Control;

/// <summary>IMU 固件专用对话框：总线参数 + 6 颗 IMU 各自的 I2C 引脚。</summary>
public partial class ImuSetupDialog : Window
{
    private readonly (ComboBox Sda, ComboBox Scl)[] _slots;

    public ImuSetupDialog(MainVm vm, string packageLabel)
    {
        InitializeComponent();

        _slots = new[]
        {
            (HandSdaComboBox, HandSclComboBox),
            (ThumbSdaComboBox, ThumbSclComboBox),
            (IndexSdaComboBox, IndexSclComboBox),
            (MiddleSdaComboBox, MiddleSclComboBox),
            (RingSdaComboBox, RingSclComboBox),
            (PinkySdaComboBox, PinkySclComboBox),
        };

        PackageTextBlock.Text = string.IsNullOrWhiteSpace(packageLabel) ? "未选择固件" : packageLabel;
        PortTextBlock.Text = string.IsNullOrWhiteSpace(vm.FirmwarePort) ? "未选择串口" : vm.FirmwarePort;

        var rates = new[] { 50, 100, 200 }
            .Select(r => new Option { Value = r.ToString(), Label = $"{r} Hz" })
            .ToList();
        Bind(RateComboBox, rates, vm.FirmwareImuHz is 50 or 100 or 200 ? vm.FirmwareImuHz.ToString() : "50");

        var maps = new List<Option>
        {
            new() { Value = "x,y,z", Label = "默认（X 右 / Y 前 / Z 上）" },
            new() { Value = "x,-z,y", Label = "Y 轴朝上（竖装）" },
            new() { Value = "x,z,-y", Label = "Y 轴朝下（倒装）" },
            new() { Value = "-x,y,z", Label = "X 轴反向" },
        };
        Bind(AxisMapComboBox, maps, string.IsNullOrWhiteSpace(vm.FirmwareImuMap) ? "x,y,z" : vm.FirmwareImuMap);

        var pins = new List<Option> { new() { Value = "-1", Label = "不使用" } };
        pins.AddRange(Enumerable.Range(1, 13).Select(i => new Option { Value = i.ToString(), Label = $"GPIO{i}" }));

        var sdaList = ParseList(vm.FirmwareImuSdaList, new[] { 1, 3, 5, 7, 9, 11 });
        var sclList = ParseList(vm.FirmwareImuSclList, new[] { 2, 4, 6, 8, 10, 12 });

        for (var i = 0; i < _slots.Length; i++)
        {
            Bind(_slots[i].Sda, pins, sdaList[i].ToString());
            Bind(_slots[i].Scl, pins, sclList[i].ToString());
        }
    }

    public int ImuHz => SelectedInt(RateComboBox, 50);

    public string ImuMap => AxisMapComboBox.SelectedValue as string ?? "x,y,z";

    /// <summary>六个位置（手背 / 拇指 / 食指 / 中指 / 无名指 / 小指）的 SDA 引脚列表。</summary>
    public string ImuSdaList => string.Join(",", _slots.Select(slot => SelectedInt(slot.Sda, -1)));

    public string ImuSclList => string.Join(",", _slots.Select(slot => SelectedInt(slot.Scl, -1)));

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

    private static int[] ParseList(string? text, int[] fallback)
    {
        var result = (int[])fallback.Clone();
        if (string.IsNullOrWhiteSpace(text))
        {
            return result;
        }

        var parts = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var i = 0; i < result.Length && i < parts.Length; i++)
        {
            if (int.TryParse(parts[i], out var value) && value >= -1 && value <= 48)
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

# ---------- 3) VM ----------
vm = CTL / "Core" / "ViewModels.cs"
vt = vm.read_text(encoding="utf-8")
old = '    public string FirmwareImuChannels { get; set; } = "0,1,2,3,4,5";'
new = ('    public string FirmwareImuSdaList { get; set; } = "1,3,5,7,9,11";\n'
       '    public string FirmwareImuSclList { get; set; } = "2,4,6,8,10,12";')
if vt.count(old) != 1:
    raise SystemExit("vm count=" + str(vt.count(old)))
vt = vt.replace(old, new, 1)
vm.write_text(vt, encoding="utf-8")
print("patched: VM 引脚列表")

# ---------- 4) Backend ----------
b = CTL / "MainWindow.Backend.cs"
bt = b.read_text(encoding="utf-8")

old = "            _vm.FirmwareImuSda = imuDialog.ImuSda;\n            _vm.FirmwareImuScl = imuDialog.ImuScl;"
new = "            _vm.FirmwareImuSdaList = imuDialog.ImuSdaList;\n            _vm.FirmwareImuSclList = imuDialog.ImuSclList;"
if bt.count(old) != 1:
    raise SystemExit("backend assign count=" + str(bt.count(old)))
bt = bt.replace(old, new, 1)

old2 = '''            $"OFADC_CFG imu_sda={_vm.FirmwareImuSda}&imu_scl={_vm.FirmwareImuScl}" +
            $"&imu_hz={_vm.FirmwareImuHz}&imu_map={_vm.FirmwareImuMap}" +
            $"&imu_ch={_vm.FirmwareImuChannels}";'''
new2 = '''            $"OFADC_CFG imu_sda={_vm.FirmwareImuSdaList}&imu_scl={_vm.FirmwareImuSclList}" +
            $"&imu_hz={_vm.FirmwareImuHz}&imu_map={_vm.FirmwareImuMap}";'''
if bt.count(old2) != 1:
    raise SystemExit("backend cmd count=" + str(bt.count(old2)))
bt = bt.replace(old2, new2, 1)

old3 = '''                $"IMU 配置已下发：SDA={_vm.FirmwareImuSda} SCL={_vm.FirmwareImuScl} " +
                $"{_vm.FirmwareImuHz}Hz 映射={_vm.FirmwareImuMap} 通道={_vm.FirmwareImuChannels}");'''
new3 = '''                $"IMU 配置已下发：SDA=[{_vm.FirmwareImuSdaList}] SCL=[{_vm.FirmwareImuSclList}] " +
                $"{_vm.FirmwareImuHz}Hz 映射={_vm.FirmwareImuMap}");'''
if bt.count(old3) != 1:
    raise SystemExit("backend log count=" + str(bt.count(old3)))
bt = bt.replace(old3, new3, 1)
b.write_text(bt, encoding="utf-8")
print("patched: Backend 引脚列表")
