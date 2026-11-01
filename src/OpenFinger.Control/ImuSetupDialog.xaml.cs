using System.Windows;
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

        var sdaList = ParseList(vm.FirmwareImuSdaList, new[] { -1, -1, -1, -1, -1, -1 });
        var sclList = ParseList(vm.FirmwareImuSclList, new[] { -1, -1, -1, -1, -1, -1 });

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

    public bool ConfigOnlyRequested { get; private set; }

    private void OnConfirmClick(object sender, RoutedEventArgs e) => DialogResult = true;

    /// <summary>
    /// 只把 IMU 引脚/频率/轴向写进设备，不写固件；调用方据此跳过刷写流程。
    /// </summary>
    private void OnConfigOnlyClick(object sender, RoutedEventArgs e)
    {
        ConfigOnlyRequested = true;
        DialogResult = true;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => DialogResult = false;

    private sealed class Option
    {
        public string Value { get; init; } = string.Empty;
        public string Label { get; init; } = string.Empty;
    }
}
