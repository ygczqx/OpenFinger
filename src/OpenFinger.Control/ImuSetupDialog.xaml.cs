using System.Windows;
using System.Windows.Controls;
using OpenFinger.Control.Core;

namespace OpenFinger.Control;

/// <summary>IMU 固件专用对话框：总线参数 + 6 颗 IMU 各自的 I2C 引脚。</summary>
public partial class ImuSetupDialog : Window
{
    private readonly int _reportRateHz;
    private readonly (ComboBox Sda, ComboBox Scl)[] _slots;

    public ImuSetupDialog(MainVm vm, string packageLabel)
    {
        InitializeComponent();

        _reportRateHz = vm.FirmwareReportRateHz > 0 ? vm.FirmwareReportRateHz : 30;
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

        AttachPinConflictHandlers();
        RefreshPinConflicts();
    }

    /// <summary>上报频率统一由固件刷写页的「回报率」提供。</summary>
    public int ImuHz => _reportRateHz;

    public string ImuMap => AxisMapComboBox.SelectedValue as string ?? "x,y,z";

    /// <summary>六个位置（手背 / 拇指 / 食指 / 中指 / 无名指 / 小指）的 SDA 引脚列表。</summary>
    public string ImuSdaList => string.Join(",", _slots.Select(slot => SelectedInt(slot.Sda, -1)));

    public string ImuSclList => string.Join(",", _slots.Select(slot => SelectedInt(slot.Scl, -1)));


    /// <summary>给 6 路 SDA/SCL 下拉挂上冲突检测（选择一变就重新算）。</summary>
    private void AttachPinConflictHandlers()
    {
        foreach (var slot in _slots)
        {
            slot.Sda.SelectionChanged += (_, _) => RefreshPinConflicts();
            slot.Scl.SelectionChanged += (_, _) => RefreshPinConflicts();
        }
    }

    /// <summary>
    /// IMU 引脚冲突检测：同一个 GPIO 被两个位置用（或同一颗 IMU 的 SDA=SCL）就算冲突，
    /// 冲突的下拉框套红色边框。共享/频率/轴映射不参与。
    /// </summary>
    private void RefreshPinConflicts()
    {
        var owners = new Dictionary<int, List<ComboBox>>();

        void Add(ComboBox box)
        {
            var pin = SelectedInt(box, -1);
            if (pin < 0)
            {
                return;
            }

            if (!owners.TryGetValue(pin, out var list))
            {
                list = new List<ComboBox>();
                owners[pin] = list;
            }

            list.Add(box);
        }

        foreach (var slot in _slots)
        {
            Add(slot.Sda);
            Add(slot.Scl);
        }

        var conflicting = new HashSet<ComboBox>();
        foreach (var pair in owners)
        {
            if (pair.Value.Count > 1)
            {
                foreach (var box in pair.Value)
                {
                    conflicting.Add(box);
                }
            }
        }

        foreach (var slot in _slots)
        {
            SetConflictRing(slot.Sda, conflicting.Contains(slot.Sda));
            SetConflictRing(slot.Scl, conflicting.Contains(slot.Scl));
        }
    }

    /// <summary>显示/隐藏下拉框模板里的红色冲突边框。</summary>
    private static void SetConflictRing(ComboBox comboBox, bool conflict)
    {
        comboBox.ApplyTemplate();
        if (comboBox.Template?.FindName("ConflictRing", comboBox) is Border ring)
        {
            ring.Visibility = conflict ? Visibility.Visible : Visibility.Collapsed;
        }
    }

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
