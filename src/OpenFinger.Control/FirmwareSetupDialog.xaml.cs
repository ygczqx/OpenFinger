using System.Collections;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace OpenFinger.Control;

public partial class FirmwareSetupDialog : Window
{
    private bool _suppressJoystickAutoFill;

    private readonly FirmwareConfig _defaultConfig;
    private readonly string _target;
    private readonly Dictionary<string, FingerField> _fingerFields;

    // 同型固件刷写时沿用的"追踪开关模式"（界面没有这个下拉，只能从设备带过来）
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

    public FirmwareSetupDialog(MainVm vm, string packageLabel, string bootHint, DeviceVm? devicePins = null)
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
        if (devicePins is not null)
        {
            // 同型固件：直接用待刷写板子当前的接线覆盖
            SetFingerPin("thumb", devicePins.ThumbPin);
            SetFingerPin("index", devicePins.IndexPin);
            SetFingerPin("middle", devicePins.MiddlePin);
            SetFingerPin("ring", devicePins.RingPin);
            SetFingerPin("pinky", devicePins.PinkyPin);
        }

        ConfigurePinCombo(TrackingSwitchComboBox, switchOptions,
            devicePins?.TrackingSwitchPin ?? vm.FirmwareTrackingSwitchPin);

        // 追踪开关"模式"下拉已经从界面移除（固件页只保留引脚），
        // 这里不要往引脚下拉里塞模式字符串（会把 int 型 SelectedValue 转换炸掉）。
        _reuseTrackingMode = devicePins?.TrackingSwitchMode;

        // 震动反馈：与按键一样用开关类引脚候选，但"不使用"文案单独一份
        var hapticOptions = switchOptions
            .Select(o => o.Value == -1
                ? new FirmwarePinOption { Value = -1, Label = "不使用震动反馈" }
                : o)
            .ToList();
        ConfigurePinCombo(HapticComboBox, hapticOptions, devicePins?.HapticPin ?? vm.FirmwareHapticPin);

        // 震动强度 / 时长已从界面移除，使用固件默认值
        ConfigurePinCombo(JoystickVrxComboBox, optionalAdcOptions,
            devicePins?.JoystickVrxPin ?? vm.FirmwareJoystickVrxPin);

        // 选了 VRX 之后，VRY / SW 自动"顺延"选择相邻引脚（递增：VRX → VRY → SW）
        if (JoystickVrxComboBox is not null)
        {
            JoystickVrxComboBox.SelectionChanged += OnJoystickVrxSelectionChanged;
        }

        ConfigurePinCombo(JoystickVryComboBox, optionalAdcOptions,
            devicePins?.JoystickVryPin ?? vm.FirmwareJoystickVryPin);
        ConfigurePinCombo(JoystickSwComboBox, optionalSwitchOptions,
            devicePins?.JoystickSwPin ?? vm.FirmwareJoystickSwPin);
        ConfigurePinCombo(BatteryAdcComboBox, vm.FirmwareBatteryAdcPinOptions.ToList(),
            devicePins?.BatteryAdcPin ?? vm.FirmwareBatteryAdcPin);
        // 充电检测的"不使用"文案要与摇杆按键区分开
        var chargeOptions = optionalSwitchOptions
            .Select(o => o.Value == -1
                ? new FirmwarePinOption { Value = -1, Label = "不使用电池检测" }
                : o)
            .ToList();
        ConfigurePinCombo(BatteryChargeComboBox, chargeOptions,
            devicePins?.BatteryChargePin ?? vm.FirmwareBatteryChargePin);
        // 三个独立按键默认“不使用按键”，由用户在本次刷写时选择。
        ConfigurePinCombo(ButtonSystemComboBox, buttonOptions, devicePins?.ButtonSystemPin ?? -1);
        ConfigurePinCombo(ButtonAComboBox, buttonOptions, devicePins?.ButtonAPin ?? -1);

        // 按键引脚：选了 A 之后，B / 系统键自动顺延（A → B → 系统键，递增）
        if (ButtonAComboBox is not null)
        {
            ButtonAComboBox.SelectionChanged += OnButtonASelectionChanged;
        }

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

    /// <summary>震动强度使用固件默认值（255 = 最强）。</summary>
    public int HapticDuty => 255;

    /// <summary>震动时长使用固件默认值（200 ms）。</summary>
    public int HapticPulseMs => 200;

    /// <summary>
    /// 开关模式已从界面移除：选了追踪开关引脚就用"接地按下（内部上拉）"这种最常见的接法，
    /// 没选引脚则保持 disabled（固件只认 disabled / active_high_pulldown / active_low_pullup）。
    /// </summary>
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

        // 只有"必须拦下"的错误才禁用按钮；引脚冲突之类只提醒，允许继续刷写
        _validationBlocksFlash = hasMessage && _validationMessageIsBlocking;

        // 引脚冲突只用红框提示，不再弹红色提示卡片；硬错误仍然显示
        ValidationBorder.Visibility = _validationBlocksFlash ? Visibility.Visible : Visibility.Collapsed;
        ValidationTextBlock.Text = message;
        ConfirmButton.IsEnabled = !_validationBlocksFlash;
    }

    // true = 这条提示必须拦下刷写；false = 只是提示
    private bool _validationMessageIsBlocking;
    private bool _validationBlocksFlash;


    /// <summary>
    /// 引脚冲突时把这个引脚选项的边框变红（实时，选择一变就刷新）；不冲突的恢复原样。
    /// 共享来源下拉不参与。
    /// </summary>
    private void HighlightConflictingPins()
    {
        var effectivePins = ResolveEffectivePins(out _);

        // 引脚 -> 用到它的下拉框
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

        // 共用来源（共享某根手指）的手指不参与冲突判断：它的引脚是派生出来的，不是独立选择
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
            // 共用来源的引脚下拉直接不标红
            var conflict = conflicting.Contains(comboBox) && !sharedFingers.Contains(comboBox);
            SetConflictRing(comboBox, conflict);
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
        if (_validationBlocksFlash)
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
