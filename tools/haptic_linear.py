"""Haptic card: linear 0-255 strength / 100-300ms time, debounce + one-shot test buzz."""
from pathlib import Path

CTL = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control"

# ---------- XAML ----------
x = CTL / "Pages" / "CalibrationPage.xaml"
t = x.read_text(encoding="utf-8")


def patch(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 强度滑块：0~255 线性
patch('''<Slider x:Name="HapticSensitivitySlider"''',
      '''<Slider x:Name="HapticSensitivitySlider"''', "强度滑块标识")
t = t.replace('''<Slider x:Name="HapticSensitivitySlider"
                                               Style="{StaticResource AppSliderStyle}"
                                               Minimum="1"
                                               Maximum="3"
                                               Value="2"''',
              '''<Slider x:Name="HapticSensitivitySlider"
                                               Style="{StaticResource AppSliderStyle}"
                                               Minimum="0"
                                               Maximum="255"
                                               TickFrequency="1"
                                               Value="200"''', 1)
print("patched: 强度 0~255")

# 时长滑块：100~300 线性
t = t.replace('''<Slider x:Name="HapticAntiShakeSlider"
                                               Style="{StaticResource AppSliderStyle}"
                                               Minimum="1"
                                               Maximum="3"
                                               Value="2"''',
              '''<Slider x:Name="HapticAntiShakeSlider"
                                               Style="{StaticResource AppSliderStyle}"
                                               Minimum="100"
                                               Maximum="300"
                                               TickFrequency="10"
                                               Value="200"''', 1)
print("patched: 时长 100~300")

# 去掉吸附（保留线性）
t = t.replace('IsSnapToTickEnabled="True"', 'IsSnapToTickEnabled="False"')
x.write_text(t, encoding="utf-8")

# ---------- 代码后置 ----------
c = CTL / "Pages" / "CalibrationPage.xaml.cs"
t = c.read_text(encoding="utf-8")
start = t.find("    private static readonly int[] HapticDutySteps")
end = t.find("    public void SetAdvancedMode(bool enabled)")
if start < 0 or end < 0 or end <= start:
    raise SystemExit("找不到旧的震动方法块")

new_code = '''    private readonly DispatcherTimer _hapticDebounce = new() { Interval = TimeSpan.FromMilliseconds(450) };

    /// <summary>
    /// 震动强度 / 时长滑块变化：更新文字，并在停止滑动 450ms 后下发一次
    /// （带 haptic_test=1，让马达立刻按当前时长震动一下作为试震）。
    /// </summary>
    private void OnHapticSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (HapticSensitivityValueText is null || HapticAntiShakeValueText is null
            || HapticSensitivitySlider is null || HapticAntiShakeSlider is null)
        {
            return;
        }

        var duty = (int)Math.Round(HapticSensitivitySlider.Value);
        var pulse = (int)Math.Round(HapticAntiShakeSlider.Value);
        HapticSensitivityValueText.Text = $"{duty}";
        HapticAntiShakeValueText.Text = $"{pulse} ms";

        _hapticDebounce.Stop();
        _hapticDebounce.Start();
    }

    private void OnHapticDebounceTick(object? sender, EventArgs e)
    {
        _hapticDebounce.Stop();

        if (HapticSensitivitySlider is null || HapticAntiShakeSlider is null)
        {
            return;
        }

        var duty = (int)Math.Round(HapticSensitivitySlider.Value);
        var pulse = (int)Math.Round(HapticAntiShakeSlider.Value);
        GetOwnerWindow()?.ApplyHapticSettings(duty, pulse, testBuzz: true);
    }

'''
t = t[:start] + new_code + t[end:]

# 构造函数里挂 debounce 事件
ctor = t.find("    public CalibrationPage()")
if ctor < 0:
    raise SystemExit("找不到构造函数")
brace = t.find("{", ctor)
t = t[:brace+1] + "\n        _hapticDebounce.Tick += OnHapticDebounceTick;" + t[brace+1:]
c.write_text(t, encoding="utf-8")
print("patched: 代码后置（防抖 + 试震）")

# ---------- 后端 ----------
b = CTL / "MainWindow.Backend.cs"
t = b.read_text(encoding="utf-8")
old_sig = '''    public void ApplyHapticSettings(int duty, int pulseMs)
    {
        var device = _vm.SelectedDevice
            ?? _vm.Devices.FirstOrDefault(item => !string.IsNullOrWhiteSpace(item.StaIp));

        if (device is null)
        {
            SetPinnedStatusLine("没有可用的设备，无法下发震动设置。", 6);
            return;
        }

        SendUdpConfig(device, $"OFADC_CFG haptic_duty={duty}&haptic_pulse_ms={pulseMs}", out var reason);
        SetPinnedStatusLine(string.IsNullOrEmpty(reason)
            ? $"震动设置已下发：强度 {duty} / 时长 {pulseMs}ms"
            : $"震动设置下发失败：{reason}", 6);
    }'''
new_sig = '''    public void ApplyHapticSettings(int duty, int pulseMs, bool testBuzz = false)
    {
        var device = _vm.SelectedDevice
            ?? _vm.Devices.FirstOrDefault(item => !string.IsNullOrWhiteSpace(item.StaIp));

        if (device is null)
        {
            SetPinnedStatusLine("没有可用的设备，无法下发震动设置。", 6);
            return;
        }

        var cmd = $"OFADC_CFG haptic_duty={duty}&haptic_pulse_ms={pulseMs}";
        if (testBuzz)
        {
            cmd += "&haptic_test=1";
        }

        SendUdpConfig(device, cmd, out var reason);
        SetPinnedStatusLine(string.IsNullOrEmpty(reason)
            ? $"震动设置已下发：强度 {duty} / 时长 {pulseMs}ms"
            : $"震动设置下发失败：{reason}", 6);
    }'''
if t.count(old_sig) != 1:
    raise SystemExit(f"backend count={t.count(old_sig)}")
t = t.replace(old_sig, new_sig, 1)
b.write_text(t, encoding="utf-8")
print("patched: Backend 支持 testBuzz")
