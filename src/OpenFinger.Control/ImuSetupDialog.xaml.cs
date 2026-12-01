using System.Windows;
using System.Windows.Controls;
using OpenFinger.Control.Core;

namespace OpenFinger.Control;

/// <summary>IMU 固件专用对话框：总线参数 + 6 颗 IMU 各自的 I2C 引脚与轴向映射。</summary>
public partial class ImuSetupDialog : Window
{
    private readonly int _reportRateHz;
    private readonly (ComboBox Sda, ComboBox Scl)[] _slots;
    private readonly ComboBox[] _mapBoxes;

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
        _mapBoxes = new[]
        {
            HandMapComboBox,
            ThumbMapComboBox,
            IndexMapComboBox,
            MiddleMapComboBox,
            RingMapComboBox,
            PinkyMapComboBox,
        };

        PackageTextBlock.Text = string.IsNullOrWhiteSpace(packageLabel) ? "未选择固件" : packageLabel;
        PortTextBlock.Text = string.IsNullOrWhiteSpace(vm.FirmwarePort) ? "未选择串口" : vm.FirmwarePort;

        var maps = BuildMapOptions();
        var defaultMap = string.IsNullOrWhiteSpace(vm.FirmwareImuMap) ? "x,y,z" : vm.FirmwareImuMap;

        // 每颗 IMU 的映射：优先用存下来的列表，没有就全部用默认值
        var mapList = ParseMapList(vm.FirmwareImuMapList, defaultMap);
        for (var i = 0; i < _mapBoxes.Length; i++)
        {
            Bind(_mapBoxes[i], maps, mapList[i]);
        }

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

    /// <summary>
    /// 可选的轴向映射。文案按「传感器怎么贴的」来写，而不是「数学上怎么置换」，
    /// 前面带一个方向符号，便于扫一眼挑出对应项。
    /// </summary>
    private static List<Option> BuildMapOptions()
    {
        var list = new List<Option>
        {
            new() { Value = "x,y,z",    Label = "↑ 平放（默认：X 右 / Y 前 / Z 上）" },
            new() { Value = "x,-z,y",   Label = "↑ 竖放（绕 X 转 90°，Y 朝上）" },
            new() { Value = "x,z,-y",   Label = "↓ 倒放（绕 X 转 -90°，Y 朝下）" },
            new() { Value = "y,-x,z",   Label = "↻ 横放（绕 Z 转 90°）" },
            new() { Value = "-y,x,z",   Label = "↺ 横放（绕 Z 转 -90°）" },
            new() { Value = "-x,-y,z",  Label = "⟲ 翻转（绕 Z 转 180°）" },
            new() { Value = "-x,y,-z",  Label = "⟲ 翻转（绕 Y 转 180°）" },
            new() { Value = "x,y,-z",   Label = "⇅ Z 轴反向（芯片贴反在背面）" },
            new() { Value = "-x,y,z",   Label = "⇄ X 轴反向" },
            new() { Value = "x,-y,z",   Label = "⇄ Y 轴反向" },
            new() { Value = "-x,-y,-z", Label = "✕ 三轴全反向（镜像安装）" },
            new() { Value = "y,x,z",    Label = "⇄ XY 互换（芯片转了 90° 且左右颠倒）" },
            new() { Value = "z,y,x",    Label = "⇄ XZ 互换（芯片立起来贴）" },
            new() { Value = "-z,y,x",   Label = "⇄ XZ 互换 + X 反向" },
        };

        return list;
    }

    /// <summary>把 "a|b|c|d|e|f" 拆成 6 份；老格式单份 "x,y,z" 则 6 颗统一。</summary>
    private static string[] ParseMapList(string? text, string fallback)
    {
        var result = Enumerable.Repeat(fallback, 6).ToArray();
        if (string.IsNullOrWhiteSpace(text))
        {
            return result;
        }

        var parts = text.Split('|', StringSplitOptions.TrimEntries);
        if (parts.Length == 1)
        {
            for (var i = 0; i < result.Length; i++)
            {
                result[i] = parts[0];
            }

            return result;
        }

        for (var i = 0; i < result.Length && i < parts.Length; i++)
        {
            if (!string.IsNullOrWhiteSpace(parts[i]))
            {
                result[i] = parts[i];
            }
        }

        return result;
    }

    /// <summary>上报频率统一由固件刷写页的「回报率」提供。</summary>
    public int ImuHz => _reportRateHz;

    /// <summary>
    /// 单份映射（兼容旧字段）：统一映射下拉已删除，这里取手背那颗的映射。
    /// 真正下发用的是 ImuMapList。
    /// </summary>
    public string ImuMap => _mapBoxes[0].SelectedValue as string ?? "x,y,z";

    /// <summary>6 颗各自映射，形如 "x,y,z|x,-z,y|..."。</summary>
    public string ImuMapList => string.Join("|", _mapBoxes.Select(box => box.SelectedValue as string ?? "x,y,z"));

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
