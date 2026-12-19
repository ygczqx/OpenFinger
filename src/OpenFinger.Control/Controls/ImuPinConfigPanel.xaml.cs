using System.Windows;
using System.Windows.Controls;

namespace OpenFinger.Control.Controls;

/// <summary>
/// IMU 引脚配置面板：6 颗 IMU 各自的 SDA / SCL / 轴向映射。
/// 页面内嵌和刷写对话框共用这一份，避免两边 UI 与校验逻辑漂移。
/// </summary>
public partial class ImuPinConfigPanel : UserControl
{
    private readonly (ComboBox Sda, ComboBox Scl)[] _slots;
    private readonly ComboBox[] _mapBoxes;

    public ImuPinConfigPanel()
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
        _mapBoxes = new[]
        {
            HandMapComboBox,
            ThumbMapComboBox,
            IndexMapComboBox,
            MiddleMapComboBox,
            RingMapComboBox,
            PinkyMapComboBox,
        };

        // 冲突检测只在构造时挂一次；Initialize 可能被「读取配置」反复调用，
        // 在那里挂事件会累积出重复处理器。
        foreach (var slot in _slots)
        {
            slot.Sda.SelectionChanged += (_, _) => RefreshConflicts();
            slot.Scl.SelectionChanged += (_, _) => RefreshConflicts();
        }
    }

    /// <summary>用户点了「读取配置」：由宿主页面负责串口读取，读完后调用 Initialize 覆盖。</summary>
    public event EventHandler? ReadConfigRequested;

    /// <summary>「固件写入」：刷写固件 + 下发配置。</summary>
    public event EventHandler? FlashFirmwareRequested;

    /// <summary>「引脚配置写入」：只下发引脚配置，不写固件。</summary>
    public event EventHandler? WritePinConfigRequested;

    /// <summary>「验证设备」：重新读取板子固件信息。</summary>
    public event EventHandler? ReverifyRequested;

    /// <summary>「清空日志」：清空刷写过程记录。</summary>
    public event EventHandler? ClearLogRequested;

    /// <summary>刷写期间统一禁用/启用底部操作按钮。</summary>
    public void SetActionButtonsEnabled(bool enabled)
    {
        ClearLogButton.IsEnabled = enabled;
        ReverifyButton.IsEnabled = enabled;
        WritePinConfigButton.IsEnabled = enabled;
        FlashFirmwareButton.IsEnabled = enabled;
    }

    private void OnReadConfigClick(object sender, RoutedEventArgs e)
        => ReadConfigRequested?.Invoke(this, EventArgs.Empty);

    private void OnFlashFirmwareClick(object sender, RoutedEventArgs e)
        => FlashFirmwareRequested?.Invoke(this, EventArgs.Empty);

    private void OnWritePinConfigClick(object sender, RoutedEventArgs e)
        => WritePinConfigRequested?.Invoke(this, EventArgs.Empty);

    private void OnReverifyClick(object sender, RoutedEventArgs e)
        => ReverifyRequested?.Invoke(this, EventArgs.Empty);

    private void OnClearLogClick(object sender, RoutedEventArgs e)
        => ClearLogRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>用给定的引脚列表 / 映射列表初始化控件。</summary>
    /// <param name="sdaList">形如 "-1,1,3,-1,-1,-1"</param>
    /// <param name="sclList">形如 "-1,2,4,-1,-1,-1"</param>
    /// <param name="mapList">形如 "x,y,z|x,-z,y|..."</param>
    /// <param name="defaultMap">列表缺失时的兜底映射</param>
    /// <param name="target">目标板型；决定引脚候选（C3 与 S3 的排针不同）。</param>
    public void Initialize(string? sdaList, string? sclList, string? mapList, string defaultMap, string? target = null)
    {
        var pins = new List<PinOption> { new() { Value = "-1", Label = "不使用" } };
        pins.AddRange(FirmwareTargetCatalog.Get(target).AdcPins
            .Select(pin => new PinOption { Value = pin.ToString(), Label = $"GPIO{pin}" }));

        var maps = BuildMapOptions();
        var sdaValues = ParsePinList(sdaList);
        var sclValues = ParsePinList(sclList);
        var mapValues = ParseMapList(mapList, defaultMap);

        for (var i = 0; i < _slots.Length; i++)
        {
            BindPin(_slots[i].Sda, pins, sdaValues[i].ToString());
            BindPin(_slots[i].Scl, pins, sclValues[i].ToString());
            BindMap(_mapBoxes[i], maps, mapValues[i]);
        }

        RefreshConflicts();
    }

    public string ImuSdaList => string.Join(",", _slots.Select(slot => SelectedInt(slot.Sda, -1)));

    public string ImuSclList => string.Join(",", _slots.Select(slot => SelectedInt(slot.Scl, -1)));

    public string ImuMapList => string.Join("|", _mapBoxes.Select(box => box.SelectedValue as string ?? "x,y,z"));

    /// <summary>手背那颗的映射，兼容旧的单份 imu_map 字段。</summary>
    public string ImuMap => _mapBoxes[0].SelectedValue as string ?? "x,y,z";

    /// <summary>同一个 GPIO 被两个位置使用（或 SDA=SCL）就标红。</summary>
    private void RefreshConflicts()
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

    private static void SetConflictRing(ComboBox comboBox, bool conflict)
    {
        comboBox.ApplyTemplate();
        if (comboBox.Template?.FindName("ConflictRing", comboBox) is Border ring)
        {
            ring.Visibility = conflict ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private static void BindPin(ComboBox box, IEnumerable<PinOption> options, string selected)
    {
        box.ItemsSource = options;
        box.DisplayMemberPath = nameof(PinOption.Label);
        box.SelectedValuePath = nameof(PinOption.Value);
        box.SelectedValue = selected;
        if (box.SelectedIndex < 0)
        {
            box.SelectedIndex = 0;
        }
    }

    private static void BindMap(ComboBox box, IEnumerable<PinOption> options, string selected)
    {
        box.ItemsSource = options;
        box.DisplayMemberPath = nameof(PinOption.Label);
        box.SelectedValuePath = nameof(PinOption.Value);
        box.SelectedValue = selected;
        if (box.SelectedIndex < 0)
        {
            box.SelectedIndex = 0;
        }
    }

    private static int SelectedInt(ComboBox box, int fallback) =>
        box.SelectedValue is string text && int.TryParse(text, out var value) ? value : fallback;

    private static int[] ParsePinList(string? text)
    {
        var result = Enumerable.Repeat(-1, 6).ToArray();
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

    /// <summary>
    /// 可选的轴向映射。文案按「传感器怎么贴的」来写，而不是「数学上怎么置换」，
    /// 前面带一个方向符号，便于扫一眼挑出对应项。
    /// </summary>
    private static List<PinOption> BuildMapOptions()
    {
        return new List<PinOption>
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
    }

    private sealed class PinOption
    {
        public string Value { get; init; } = string.Empty;
        public string Label { get; init; } = string.Empty;
    }
}
