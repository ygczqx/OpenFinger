using System.Collections;
using System.Windows;
using System.Windows.Controls;

namespace OpenFinger.Control.Controls;
/// <summary>
/// POT（电位器）固件的引脚配置面板：手指输入 / 共享来源 / 追踪开关 / 震动 / 摇杆 / 按键 / 电池。
/// 页面内嵌和刷写对话框共用这一份，避免两边 UI 与校验逻辑漂移。
/// </summary>
public partial class PotPinConfigPanel : UserControl
{
    private bool _suppressAutoFill;
    private FirmwareConfig _defaultConfig = new();
    private readonly Dictionary<string, FingerField> _fingerFields = new(StringComparer.OrdinalIgnoreCase);
    private string? _reuseTrackingMode;

    private sealed class FingerField
    {
        public required string Key { get; init; }
        public required string Label { get; init; }
        public required ComboBox PinComboBox { get; init; }
        public required ComboBox ShareComboBox { get; init; }
    }

    private sealed class ShareOption
    {
        public string Value { get; init; } = string.Empty;
        public string Label { get; init; } = string.Empty;
    }

    public PotPinConfigPanel()
    {
        InitializeComponent();

        _fingerFields = new Dictionary<string, FingerField>(StringComparer.OrdinalIgnoreCase)
        {
            ["thumb"] = new FingerField { Key = "thumb", Label = "拇指", PinComboBox = ThumbComboBox, ShareComboBox = ThumbShareComboBox },
            ["index"] = new FingerField { Key = "index", Label = "食指", PinComboBox = IndexComboBox, ShareComboBox = IndexShareComboBox },
            ["middle"] = new FingerField { Key = "middle", Label = "中指", PinComboBox = MiddleComboBox, ShareComboBox = MiddleShareComboBox },
            ["ring"] = new FingerField { Key = "ring", Label = "无名指", PinComboBox = RingComboBox, ShareComboBox = RingShareComboBox },
            ["pinky"] = new FingerField { Key = "pinky", Label = "小指", PinComboBox = PinkyComboBox, ShareComboBox = PinkyShareComboBox },
        };
    }

    /// <summary>用户点了「读取配置」：由宿主页面负责串口读取，读完后重新 Initialize。</summary>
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

    /// <summary>用当前 VM / 设备引脚初始化。</summary>
    public void Initialize(MainVm vm, DeviceVm? devicePins = null)
    {
        _defaultConfig = FirmwareTargetCatalog.CreateDefaultConfig(
            FirmwareTargetCatalog.NormalizeTarget(vm.FirmwareTarget));

        var adcOptions = vm.FirmwareAdcPinOptions.ToList();
        var optionalAdcOptions = vm.FirmwareOptionalAdcPinOptions.ToList();
        var switchOptions = vm.FirmwareSwitchPinOptions.ToList();
        var optionalSwitchOptions = vm.FirmwareOptionalSwitchPinOptions.ToList();
        var buttonOptions = vm.FirmwareButtonPinOptions.ToList();

        ConfigureFingerCombos(vm, adcOptions);
        if (devicePins is not null)
        {
            SetFingerPin("thumb", devicePins.ThumbPin);
            SetFingerPin("index", devicePins.IndexPin);
            SetFingerPin("middle", devicePins.MiddlePin);
            SetFingerPin("ring", devicePins.RingPin);
            SetFingerPin("pinky", devicePins.PinkyPin);
        }

        ConfigurePinCombo(TrackingSwitchComboBox, switchOptions,
            devicePins?.TrackingSwitchPin ?? vm.FirmwareTrackingSwitchPin);
        _reuseTrackingMode = devicePins?.TrackingSwitchMode;

        var hapticOptions = switchOptions
            .Select(o => o.Value == -1
                ? new FirmwarePinOption { Value = -1, Label = "不使用震动反馈" }
                : o)
            .ToList();
        ConfigurePinCombo(HapticComboBox, hapticOptions, devicePins?.HapticPin ?? vm.FirmwareHapticPin);

        ConfigurePinCombo(JoystickVrxComboBox, optionalAdcOptions,
            devicePins?.JoystickVrxPin ?? vm.FirmwareJoystickVrxPin);
        JoystickVrxComboBox.SelectionChanged += OnJoystickVrxSelectionChanged;

        ConfigurePinCombo(JoystickVryComboBox, optionalAdcOptions,
            devicePins?.JoystickVryPin ?? vm.FirmwareJoystickVryPin);
        ConfigurePinCombo(JoystickSwComboBox, optionalSwitchOptions,
            devicePins?.JoystickSwPin ?? vm.FirmwareJoystickSwPin);
        ConfigurePinCombo(BatteryAdcComboBox, vm.FirmwareBatteryAdcPinOptions.ToList(),
            devicePins?.BatteryAdcPin ?? vm.FirmwareBatteryAdcPin);

        var chargeOptions = optionalSwitchOptions
            .Select(o => o.Value == -1
                ? new FirmwarePinOption { Value = -1, Label = "不使用电池检测" }
                : o)
            .ToList();
        ConfigurePinCombo(BatteryChargeComboBox, chargeOptions,
            devicePins?.BatteryChargePin ?? vm.FirmwareBatteryChargePin);

        ConfigurePinCombo(ButtonSystemComboBox, buttonOptions, devicePins?.ButtonSystemPin ?? -1);
        ConfigurePinCombo(ButtonAComboBox, buttonOptions, devicePins?.ButtonAPin ?? -1);
        ButtonAComboBox.SelectionChanged += OnButtonASelectionChanged;
        ConfigurePinCombo(ButtonBComboBox, buttonOptions, devicePins?.ButtonBPin ?? -1);

        AttachValidationHandlers();
        RefreshShareStates();
        RefreshValidationState();
    }

    public int ThumbPin => GetResolvedFingerPin("thumb");
    public int IndexPin => GetResolvedFingerPin("index");
    public int MiddlePin => GetResolvedFingerPin("middle");
    public int RingPin => GetResolvedFingerPin("ring");
    public int PinkyPin => GetResolvedFingerPin("pinky");
    public int TrackingSwitchPin => GetSelectedPin(TrackingSwitchComboBox);
    public int HapticPin => GetSelectedPin(HapticComboBox);
    public int HapticDuty => 255;
    public int HapticPulseMs => 200;

    public string TrackingSwitchMode => GetSelectedPin(TrackingSwitchComboBox) < 0
        ? "disabled"
        : (string.IsNullOrWhiteSpace(_reuseTrackingMode) ? "active_low_pullup" : _reuseTrackingMode!);

    public int JoystickVrxPin => GetSelectedPin(JoystickVrxComboBox);
    public int JoystickVryPin => GetSelectedPin(JoystickVryComboBox);
    public int JoystickSwPin => GetSelectedPin(JoystickSwComboBox);
    public int BatteryAdcPin => GetSelectedPin(BatteryAdcComboBox);
    public int BatteryChargePin => GetSelectedPin(BatteryChargeComboBox);
    public int ButtonSystemPin => GetSelectedPin(ButtonSystemComboBox);
    public int ButtonAPin => GetSelectedPin(ButtonAComboBox);
    public int ButtonBPin => GetSelectedPin(ButtonBComboBox);

    /// <summary>当前配置是否被硬错误拦下（页面据此禁用「开始刷写」）。</summary>
    public bool HasBlockingError => _validationBlocksFlash;

    /// <summary>当前的提示文字（没有问题时为空）。</summary>
    public string ValidationMessage => ValidationTextBlock.Text;

    private void SetFingerPin(string key, int pin)
    {
        if (pin < 0 || !_fingerFields.TryGetValue(key, out var field))
        {
            return;
        }

        field.PinComboBox.SelectedValue = pin;
    }

    private void ConfigureFingerCombos(MainVm vm, IReadOnlyList<FirmwarePinOption> adcOptions)
    {
        var currentPins = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["thumb"] = vm.FirmwareThumbPin,
            ["index"] = vm.FirmwareIndexPin,
            ["middle"] = vm.FirmwareMiddlePin,
            ["ring"] = vm.FirmwareRingPin,
            ["pinky"] = vm.FirmwarePinkyPin
        };

        foreach (var field in _fingerFields.Values)
        {
            ConfigurePinCombo(field.PinComboBox, adcOptions, currentPins[field.Key]);
            ConfigureShareCombo(field.ShareComboBox, field.Key);
        }

        var firstFingerByPin = new Dictionary<int, string>();
        foreach (var key in FingerOrder())
        {
            var pin = currentPins[key];
            var field = _fingerFields[key];
            if (pin >= 0 && firstFingerByPin.TryGetValue(pin, out var sourceKey))
            {
                field.ShareComboBox.SelectedValue = sourceKey;
            }
            else
            {
                field.ShareComboBox.SelectedValue = string.Empty;
                if (pin >= 0)
                {
                    firstFingerByPin[pin] = key;
                }
            }
        }
    }

    private void ConfigureShareCombo(ComboBox comboBox, string selfKey)
    {
        var options = new List<ShareOption>
        {
            new() { Value = string.Empty, Label = "独立输入" }
        };

        foreach (var field in _fingerFields.Values.Where(item => !string.Equals(item.Key, selfKey, StringComparison.OrdinalIgnoreCase)))
        {
            options.Add(new ShareOption
            {
                Value = field.Key,
                Label = $"共用{field.Label}输入"
            });
        }

        comboBox.ItemsSource = options;
        comboBox.DisplayMemberPath = nameof(ShareOption.Label);
        comboBox.SelectedValuePath = nameof(ShareOption.Value);
    }

    private static void ConfigurePinCombo(ComboBox comboBox, IEnumerable itemsSource, int selectedValue)
    {
        comboBox.ItemsSource = itemsSource;
        comboBox.DisplayMemberPath = nameof(FirmwarePinOption.Label);
        comboBox.SelectedValuePath = nameof(FirmwarePinOption.Value);
        comboBox.SelectedValue = selectedValue;
    }

    private void OnButtonASelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressAutoFill)
        {
            return;
        }

        var a = GetSelectedPin(ButtonAComboBox);
        if (a < 0)
        {
            return;
        }

        _suppressAutoFill = true;
        try
        {
            TryAutoSelect(ButtonBComboBox, a + 1);
            TryAutoSelect(ButtonSystemComboBox, a + 2);
        }
        finally
        {
            _suppressAutoFill = false;
        }
    }

    private void OnJoystickVrxSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressAutoFill)
        {
            return;
        }

        var vrx = GetSelectedPin(JoystickVrxComboBox);
        if (vrx < 0)
        {
            return;
        }

        _suppressAutoFill = true;
        try
        {
            TryAutoSelect(JoystickVryComboBox, vrx + 1);
            TryAutoSelect(JoystickSwComboBox, vrx + 2);
        }
        finally
        {
            _suppressAutoFill = false;
        }
    }

    private static void TryAutoSelect(ComboBox? combo, int pin)
    {
        if (combo is null || pin < 0)
        {
            return;
        }

        foreach (var item in combo.Items)
        {
            if (item is FirmwarePinOption option && option.Value == pin)
            {
                combo.SelectedValue = pin;
                return;
            }
        }
    }

    private static int GetSelectedPin(ComboBox comboBox)
    {
        return comboBox.SelectedValue is int value ? value : -1;
    }

    private static IReadOnlyList<string> FingerOrder()
    {
        return ["thumb", "index", "middle", "ring", "pinky"];
    }

    private void AttachValidationHandlers()
    {
        foreach (var comboBox in _fingerFields.Values.SelectMany(field => new[] { field.PinComboBox, field.ShareComboBox })
                     .Concat(new[]
                     {
                         TrackingSwitchComboBox,
                         JoystickVrxComboBox,
                         JoystickVryComboBox,
                         JoystickSwComboBox,
                         BatteryAdcComboBox,
                         BatteryChargeComboBox,
                         HapticComboBox,
                         ButtonSystemComboBox,
                         ButtonAComboBox,
                         ButtonBComboBox
                     }))
        {
            comboBox.SelectionChanged += OnSelectionChanged;
        }
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RefreshShareStates();
        RefreshValidationState();
    }

    private void RefreshShareStates()
    {
        foreach (var field in _fingerFields.Values)
        {
            var shareKey = field.ShareComboBox.SelectedValue as string ?? string.Empty;
            field.PinComboBox.IsEnabled = string.IsNullOrWhiteSpace(shareKey);
            field.PinComboBox.Opacity = field.PinComboBox.IsEnabled ? 1.0 : 0.62;
        }
    }

    private void RefreshValidationState()
    {
        var message = BuildValidationMessage();
        HighlightConflictingPins();
        var hasMessage = !string.IsNullOrWhiteSpace(message);

        _validationBlocksFlash = hasMessage && _validationMessageIsBlocking;
        ValidationBorder.Visibility = _validationBlocksFlash ? Visibility.Visible : Visibility.Collapsed;
        ValidationTextBlock.Text = message;
    }

    private bool _validationMessageIsBlocking;
    private bool _validationBlocksFlash;

    private void HighlightConflictingPins()
    {
        var effectivePins = ResolveEffectivePins(out _);
        var owners = new Dictionary<int, List<ComboBox>>();

        void Add(int pin, ComboBox? comboBox)
        {
            if (pin < 0 || comboBox is null)
            {
                return;
            }

            if (!owners.TryGetValue(pin, out var list))
            {
                list = new List<ComboBox>();
                owners[pin] = list;
            }

            list.Add(comboBox);
        }

        var sharedFingers = new HashSet<ComboBox>();
        foreach (var field in _fingerFields.Values)
        {
            var shareKey = field.ShareComboBox.SelectedValue as string ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(shareKey))
            {
                sharedFingers.Add(field.PinComboBox);
            }
        }

        foreach (var (key, value) in effectivePins)
        {
            if (_fingerFields.TryGetValue(key, out var field) && !sharedFingers.Contains(field.PinComboBox))
            {
                Add(value, field.PinComboBox);
            }
        }

        Add(TrackingSwitchPin, TrackingSwitchComboBox);
        Add(JoystickVrxPin, JoystickVrxComboBox);
        Add(JoystickVryPin, JoystickVryComboBox);
        Add(JoystickSwPin, JoystickSwComboBox);
        Add(BatteryAdcPin, BatteryAdcComboBox);
        Add(BatteryChargePin, BatteryChargeComboBox);
        Add(HapticPin, HapticComboBox);
        Add(ButtonSystemPin, ButtonSystemComboBox);
        Add(ButtonAPin, ButtonAComboBox);
        Add(ButtonBPin, ButtonBComboBox);

        var conflicting = new HashSet<ComboBox>();
        foreach (var pair in owners)
        {
            if (pair.Value.Count > 1)
            {
                foreach (var comboBox in pair.Value)
                {
                    conflicting.Add(comboBox);
                }
            }
        }

        foreach (var comboBox in AllPinCombos())
        {
            var conflict = conflicting.Contains(comboBox) && !sharedFingers.Contains(comboBox);
            SetConflictRing(comboBox, conflict);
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

    private IEnumerable<ComboBox> AllPinCombos()
    {
        foreach (var field in _fingerFields.Values)
        {
            yield return field.PinComboBox;
        }

        yield return TrackingSwitchComboBox;
        yield return JoystickVrxComboBox;
        yield return JoystickVryComboBox;
        yield return JoystickSwComboBox;
        yield return BatteryAdcComboBox;
        yield return BatteryChargeComboBox;
        yield return HapticComboBox;
        yield return ButtonSystemComboBox;
        yield return ButtonAComboBox;
        yield return ButtonBComboBox;
    }

    private string BuildValidationMessage()
    {
        _validationMessageIsBlocking = false;
        var effectivePins = ResolveEffectivePins(out var resolveError);
        if (!string.IsNullOrWhiteSpace(resolveError))
        {
            _validationMessageIsBlocking = true;
            return resolveError;
        }

        var usedAdcPins = effectivePins.Values.Where(pin => pin >= 0).Distinct().ToHashSet();
        if (usedAdcPins.Count == 0)
        {
            _validationMessageIsBlocking = true;
            return "至少需要有一个有效的手指 ADC 输入。";
        }

        if (TrackingSwitchPin >= 0 && usedAdcPins.Contains(TrackingSwitchPin))
        {
            return "追踪开关 GPIO 不能和任意手指最终使用的 ADC GPIO 重复。";
        }

        if (TrackingSwitchPin >= 0 && (TrackingSwitchPin == JoystickVrxPin || TrackingSwitchPin == JoystickVryPin))
        {
            return "追踪开关 GPIO 不能和摇杆 VRX / VRY 重复。";
        }

        if (JoystickVrxPin >= 0 && usedAdcPins.Contains(JoystickVrxPin))
        {
            return "摇杆 VRX 不能和手指最终使用的 ADC GPIO 重复。";
        }

        if (JoystickVryPin >= 0 && usedAdcPins.Contains(JoystickVryPin))
        {
            return "摇杆 VRY 不能和手指最终使用的 ADC GPIO 重复。";
        }

        if (JoystickVrxPin >= 0 && JoystickVrxPin == JoystickVryPin)
        {
            return "摇杆 VRX 和 VRY 不能使用同一个 ADC GPIO。";
        }

        if (JoystickSwPin >= 0
            && (usedAdcPins.Contains(JoystickSwPin)
                || JoystickSwPin == TrackingSwitchPin
                || JoystickSwPin == JoystickVrxPin
                || JoystickSwPin == JoystickVryPin))
        {
            return "摇杆 SW GPIO 不能和手指、追踪开关或摇杆轴 GPIO 重复。";
        }

        if (BatteryAdcPin >= 0
            && (usedAdcPins.Contains(BatteryAdcPin)
                || BatteryAdcPin == JoystickVrxPin
                || BatteryAdcPin == JoystickVryPin))
        {
            return "电池 ADC 不能和手指或摇杆轴 ADC GPIO 重复。";
        }

        if (BatteryChargePin >= 0
            && (usedAdcPins.Contains(BatteryChargePin)
                || BatteryChargePin == TrackingSwitchPin
                || BatteryChargePin == JoystickVrxPin
                || BatteryChargePin == JoystickVryPin
                || BatteryChargePin == JoystickSwPin
                || BatteryChargePin == BatteryAdcPin))
        {
            return "充电检测 GPIO 不能和已有手指、摇杆、电池或追踪开关 GPIO 重复。";
        }

        foreach (var (label, pin) in new (string Label, int Pin)[]
                 {
                     ("系统按键", ButtonSystemPin),
                     ("A 按键", ButtonAPin),
                     ("B 按键", ButtonBPin)
                 })
        {
            if (pin < 0)
            {
                continue;
            }

            if (usedAdcPins.Contains(pin)
                || pin == TrackingSwitchPin
                || pin == JoystickVrxPin
                || pin == JoystickVryPin
                || pin == JoystickSwPin
                || pin == BatteryAdcPin
                || pin == BatteryChargePin)
            {
                return $"{label} GPIO 不能和手指、追踪开关、摇杆或电池引脚重复。";
            }
        }

        if (ButtonSystemPin >= 0
            && (ButtonSystemPin == ButtonAPin || ButtonSystemPin == ButtonBPin))
        {
            return "三个按键必须使用不同的 GPIO。";
        }

        if (ButtonAPin >= 0 && ButtonAPin == ButtonBPin)
        {
            return "三个按键必须使用不同的 GPIO。";
        }

        if (TrackingSwitchPin >= 0 && string.Equals(TrackingSwitchMode, "disabled", StringComparison.OrdinalIgnoreCase))
        {
            return "已经选择了追踪开关 GPIO，请同时设置开关模式；如果不需要追踪开关，请把 GPIO 设为“不使用追踪开关”。";
        }

        return string.Empty;
    }

    private int GetResolvedFingerPin(string key)
    {
        var pins = ResolveEffectivePins(out _);
        return pins.TryGetValue(key, out var pin) ? pin : -1;
    }

    private Dictionary<string, int> ResolveEffectivePins(out string error)
    {
        var resolved = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var localError = string.Empty;

        int Resolve(string key)
        {
            if (resolved.TryGetValue(key, out var cached))
            {
                return cached;
            }

            if (!_fingerFields.TryGetValue(key, out var field))
            {
                localError = $"未知的手指来源：{key}";
                return -1;
            }

            if (!visiting.Add(key))
            {
                localError = "共享输入存在循环引用，请检查互相共用的手指设置。";
                return -1;
            }

            var shareKey = field.ShareComboBox.SelectedValue as string ?? string.Empty;
            int pin;
            if (string.IsNullOrWhiteSpace(shareKey))
            {
                pin = GetSelectedPin(field.PinComboBox);
                if (pin < 0)
                {
                    localError = $"{field.Label}还没有选择 ADC GPIO。";
                }
            }
            else
            {
                if (string.Equals(shareKey, key, StringComparison.OrdinalIgnoreCase))
                {
                    localError = $"{field.Label}不能引用自己。";
                    pin = -1;
                }
                else if (!_fingerFields.ContainsKey(shareKey))
                {
                    localError = $"{field.Label}引用了未知的共享来源。";
                    pin = -1;
                }
                else
                {
                    pin = Resolve(shareKey);
                    if (pin < 0 && string.IsNullOrWhiteSpace(localError))
                    {
                        localError = $"{field.Label}共用了{_fingerFields[shareKey].Label}输入，但来源没有有效 ADC GPIO。";
                    }
                }
            }

            visiting.Remove(key);
            resolved[key] = pin;
            return pin;
        }

        foreach (var key in FingerOrder())
        {
            Resolve(key);
            if (!string.IsNullOrWhiteSpace(localError))
            {
                break;
            }
        }

        error = localError;
        return resolved;
    }

    /// <summary>把引脚恢复成当前固件包推荐值（页面上的「恢复推荐」按钮调用）。</summary>
    public void ResetToRecommended() => ApplyRecommendedDefaults();

    private void OnResetDefaultsClick(object sender, RoutedEventArgs e) => ApplyRecommendedDefaults();

    private void ApplyRecommendedDefaults()
    {
        ThumbComboBox.SelectedValue = _defaultConfig.ThumbPin;
        IndexComboBox.SelectedValue = _defaultConfig.IndexPin;
        MiddleComboBox.SelectedValue = _defaultConfig.MiddlePin;
        RingComboBox.SelectedValue = _defaultConfig.RingPin;
        PinkyComboBox.SelectedValue = _defaultConfig.PinkyPin;

        ThumbShareComboBox.SelectedValue = string.Empty;
        IndexShareComboBox.SelectedValue = string.Empty;
        MiddleShareComboBox.SelectedValue = string.Empty;
        RingShareComboBox.SelectedValue = string.Empty;
        PinkyShareComboBox.SelectedValue = string.Empty;

        TrackingSwitchComboBox.SelectedValue = _defaultConfig.TrackingSwitchPin;
        JoystickVrxComboBox.SelectedValue = _defaultConfig.JoystickVrxPin;
        JoystickVryComboBox.SelectedValue = _defaultConfig.JoystickVryPin;
        JoystickSwComboBox.SelectedValue = _defaultConfig.JoystickSwPin;
        BatteryAdcComboBox.SelectedValue = _defaultConfig.BatteryAdcPin;
        BatteryChargeComboBox.SelectedValue = _defaultConfig.BatteryChargePin;
        RefreshShareStates();
        RefreshValidationState();
    }
}
