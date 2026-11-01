using System.Collections;
using System.Linq;

namespace OpenFinger.Control;

public partial class FirmwareSetupDialog : Window
{
    private bool _suppressJoystickAutoFill;

    private readonly FirmwareConfig _defaultConfig;
    private readonly string _target;
    private readonly Dictionary<string, FingerField> _fingerFields;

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

    public FirmwareSetupDialog(MainVm vm, string packageLabel, string bootHint)
    {
        InitializeComponent();

        _target = FirmwareTargetCatalog.NormalizeTarget(vm.FirmwareTarget);
        _defaultConfig = FirmwareTargetCatalog.CreateDefaultConfig(_target);
        _fingerFields = CreateFingerFieldMap();

        TargetTextBlock.Text = FirmwareTargetCatalog.Get(_target).Label;
        PackageTextBlock.Text = string.IsNullOrWhiteSpace(packageLabel) ? "未选择固件" : packageLabel;
        PortTextBlock.Text = string.IsNullOrWhiteSpace(vm.FirmwarePort) ? "未选择串口" : vm.FirmwarePort;

        var adcOptions = vm.FirmwareAdcPinOptions.ToList();
        var optionalAdcOptions = vm.FirmwareOptionalAdcPinOptions.ToList();
        var switchOptions = vm.FirmwareSwitchPinOptions.ToList();
        var optionalSwitchOptions = vm.FirmwareOptionalSwitchPinOptions.ToList();
        var trackingModes = vm.FirmwareTrackingSwitchModes.ToList();
        var buttonOptions = vm.FirmwareButtonPinOptions.ToList();

        ConfigureFingerCombos(vm, adcOptions);
        ConfigurePinCombo(TrackingSwitchComboBox, switchOptions, vm.FirmwareTrackingSwitchPin);

        // 震动反馈：与按键一样用开关类引脚候选，但"不使用"文案单独一份
        var hapticOptions = switchOptions
            .Select(o => o.Value == -1
                ? new FirmwarePinOption { Value = -1, Label = "不使用震动反馈" }
                : o)
            .ToList();
        ConfigurePinCombo(HapticComboBox, hapticOptions, vm.FirmwareHapticPin);

        // 震动强度 / 时间：默认"不使用"，选中引脚后自动切到"中"
        var hapticDutyOptions = new List<FirmwarePinOption>
        {
            new() { Value = -1, Label = "不使用" },
            new() { Value = 150, Label = "低" },
            new() { Value = 200, Label = "中" },
            new() { Value = 255, Label = "高" },
        };
        var hapticPulseOptions = new List<FirmwarePinOption>
        {
            new() { Value = -1, Label = "不使用" },
            new() { Value = 150, Label = "短" },
            new() { Value = 200, Label = "中" },
            new() { Value = 250, Label = "长" },
        };
        ConfigurePinCombo(HapticDutyComboBox, hapticDutyOptions, vm.FirmwareHapticDuty);
        ConfigurePinCombo(HapticPulseComboBox, hapticPulseOptions, vm.FirmwareHapticPulseMs);

        if (HapticComboBox is not null)
        {
            HapticComboBox.SelectionChanged += OnHapticPinChanged;
        }
        ConfigurePinCombo(JoystickVrxComboBox, optionalAdcOptions, vm.FirmwareJoystickVrxPin);

        // 选了 VRX 之后，VRY / SW 自动"顺延"选择相邻引脚（递增：VRX → VRY → SW）
        if (JoystickVrxComboBox is not null)
        {
            JoystickVrxComboBox.SelectionChanged += OnJoystickVrxSelectionChanged;
        }

        ConfigurePinCombo(JoystickVryComboBox, optionalAdcOptions, vm.FirmwareJoystickVryPin);
        ConfigurePinCombo(JoystickSwComboBox, optionalSwitchOptions, vm.FirmwareJoystickSwPin);
        ConfigurePinCombo(BatteryAdcComboBox, vm.FirmwareBatteryAdcPinOptions.ToList(), vm.FirmwareBatteryAdcPin);
        // 充电检测的"不使用"文案要与摇杆按键区分开
        var chargeOptions = optionalSwitchOptions
            .Select(o => o.Value == -1
                ? new FirmwarePinOption { Value = -1, Label = "不使用电池检测" }
                : o)
            .ToList();
        ConfigurePinCombo(BatteryChargeComboBox, chargeOptions, vm.FirmwareBatteryChargePin);
        // 三个独立按键默认“不使用按键”，由用户在本次刷写时选择。
        ConfigurePinCombo(ButtonSystemComboBox, buttonOptions, -1);
        ConfigurePinCombo(ButtonAComboBox, buttonOptions, -1);

        // 按键引脚：选了 A 之后，B / 系统键自动顺延（A → B → 系统键，递增）
        if (ButtonAComboBox is not null)
        {
            ButtonAComboBox.SelectionChanged += OnButtonASelectionChanged;
        }

        ConfigurePinCombo(ButtonBComboBox, buttonOptions, -1);

        TrackingModeComboBox.ItemsSource = trackingModes;
        TrackingModeComboBox.DisplayMemberPath = nameof(FirmwareModeOption.Label);
        TrackingModeComboBox.SelectedValuePath = nameof(FirmwareModeOption.Value);
        TrackingModeComboBox.SelectedValue = string.IsNullOrWhiteSpace(vm.FirmwareTrackingSwitchMode)
            ? "disabled"
            : vm.FirmwareTrackingSwitchMode;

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

    public int HapticDuty => GetSelectedPin(HapticDutyComboBox);

    public int HapticPulseMs => GetSelectedPin(HapticPulseComboBox);

    /// <summary>
    /// 指定了震动反馈引脚后，强度与时间自动切到"中"（200 / 200）。
    /// </summary>
    private void OnHapticPinChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressJoystickAutoFill)
        {
            return;
        }

        if (GetSelectedPin(HapticComboBox) < 0)
        {
            return;
        }

        _suppressJoystickAutoFill = true;
        try
        {
            if (GetSelectedPin(HapticDutyComboBox) < 0)
            {
                HapticDutyComboBox.SelectedValue = 200;
            }

            if (GetSelectedPin(HapticPulseComboBox) < 0)
            {
                HapticPulseComboBox.SelectedValue = 200;
            }
        }
        finally
        {
            _suppressJoystickAutoFill = false;
        }
    }
    public string TrackingSwitchMode => TrackingModeComboBox.SelectedValue as string ?? "disabled";
    public int JoystickVrxPin => GetSelectedPin(JoystickVrxComboBox);
    public int JoystickVryPin => GetSelectedPin(JoystickVryComboBox);
    public int JoystickSwPin => GetSelectedPin(JoystickSwComboBox);
    public int BatteryAdcPin => GetSelectedPin(BatteryAdcComboBox);
    public int BatteryChargePin => GetSelectedPin(BatteryChargeComboBox);
    public int ButtonSystemPin => GetSelectedPin(ButtonSystemComboBox);
    public int ButtonAPin => GetSelectedPin(ButtonAComboBox);
    public int ButtonBPin => GetSelectedPin(ButtonBComboBox);

    private Dictionary<string, FingerField> CreateFingerFieldMap()
    {
        return new Dictionary<string, FingerField>(StringComparer.OrdinalIgnoreCase)
        {
            ["thumb"] = new FingerField { Key = "thumb", Label = "拇指", PinComboBox = ThumbComboBox, ShareComboBox = ThumbShareComboBox },
            ["index"] = new FingerField { Key = "index", Label = "食指", PinComboBox = IndexComboBox, ShareComboBox = IndexShareComboBox },
            ["middle"] = new FingerField { Key = "middle", Label = "中指", PinComboBox = MiddleComboBox, ShareComboBox = MiddleShareComboBox },
            ["ring"] = new FingerField { Key = "ring", Label = "无名指", PinComboBox = RingComboBox, ShareComboBox = RingShareComboBox },
            ["pinky"] = new FingerField { Key = "pinky", Label = "小指", PinComboBox = PinkyComboBox, ShareComboBox = PinkyShareComboBox }
        };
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

    /// <summary>
    /// 选好 VRX 后自动顺延：VRY = VRX-1，SW = VRX-2（都能在候选里找到才设置）。
    /// 已经手动改过的不覆盖 —— 只有当前还是默认值时才会自动填。
    /// </summary>
    /// <summary>
    /// 选好 A 按键后自动顺延：B = A+1，系统键 = A+2（候选里存在才设置）。
    /// </summary>
    private void OnButtonASelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressJoystickAutoFill)
        {
            return;
        }

        var a = GetSelectedPin(ButtonAComboBox);
        if (a < 0)
        {
            return;
        }

        _suppressJoystickAutoFill = true;
        try
        {
            TryAutoSelect(ButtonBComboBox, a + 1);
            TryAutoSelect(ButtonSystemComboBox, a + 2);
        }
        finally
        {
            _suppressJoystickAutoFill = false;
        }
    }

    private void OnJoystickVrxSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressJoystickAutoFill)
        {
            return;
        }

        var vrx = GetSelectedPin(JoystickVrxComboBox);
        if (vrx < 0)
        {
            return;
        }

        _suppressJoystickAutoFill = true;
        try
        {
            TryAutoSelect(JoystickVryComboBox, vrx + 1);
            TryAutoSelect(JoystickSwComboBox, vrx + 2);
        }
        finally
        {
            _suppressJoystickAutoFill = false;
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
            if (item is FrameworkElement { DataContext: FirmwarePinOption option } && option.Value == pin)
            {
                combo.SelectedValue = pin;
                return;
            }

            if (item is FirmwarePinOption direct && direct.Value == pin)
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
                         TrackingModeComboBox,
                         JoystickVrxComboBox,
                         JoystickVryComboBox,
                         JoystickSwComboBox,
                         BatteryAdcComboBox,
                         BatteryChargeComboBox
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
        var trackingPin = TrackingSwitchPin;
        if (trackingPin < 0)
        {
            TrackingModeComboBox.SelectedValue = "disabled";
        }

        TrackingModeComboBox.IsEnabled = trackingPin >= 0;

        var message = BuildValidationMessage();
        var hasError = !string.IsNullOrWhiteSpace(message);
        ValidationBorder.Visibility = hasError ? Visibility.Visible : Visibility.Collapsed;
        ValidationTextBlock.Text = message;
        ConfirmButton.IsEnabled = !hasError;
    }

    private string BuildValidationMessage()
    {
        var effectivePins = ResolveEffectivePins(out var resolveError);
        if (!string.IsNullOrWhiteSpace(resolveError))
        {
            return resolveError;
        }

        var usedAdcPins = effectivePins.Values.Where(pin => pin >= 0).Distinct().ToHashSet();
        if (usedAdcPins.Count == 0)
        {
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

    private void OnResetDefaultsClick(object sender, RoutedEventArgs e)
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
        TrackingModeComboBox.SelectedValue = _defaultConfig.TrackingSwitchMode;
        JoystickVrxComboBox.SelectedValue = _defaultConfig.JoystickVrxPin;
        JoystickVryComboBox.SelectedValue = _defaultConfig.JoystickVryPin;
        JoystickSwComboBox.SelectedValue = _defaultConfig.JoystickSwPin;
        BatteryAdcComboBox.SelectedValue = _defaultConfig.BatteryAdcPin;
        BatteryChargeComboBox.SelectedValue = _defaultConfig.BatteryChargePin;
        RefreshShareStates();
        RefreshValidationState();
    }


    public bool ConfigOnlyRequested { get; private set; }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        RefreshValidationState();
        if (!ConfirmButton.IsEnabled)
        {
            return;
        }

        DialogResult = true;
    }

    /// <summary>
    /// 只把当前引脚定义写进设备，不写固件；调用方据此跳过刷写流程。
    /// </summary>
    private void OnConfigOnlyClick(object sender, RoutedEventArgs e)
    {
        RefreshValidationState();
        if (!ConfirmButton.IsEnabled)
        {
            return;
        }

        ConfigOnlyRequested = true;
        DialogResult = true;
    }
}
