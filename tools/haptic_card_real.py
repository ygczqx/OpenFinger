"""Wire the 手套震动反馈设置 card to real haptic feedback (3-step sliders -> duty/pulse -> UDP)."""
from pathlib import Path

CTL = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control"


def patch(path: Path, old: str, new: str, label: str) -> None:
    t = path.read_text(encoding="utf-8")
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    path.write_text(t.replace(old, new, 1), encoding="utf-8")
    print("patched:", label)


# ---------- 1) XAML：文字、范围、事件 ----------
x = CTL / "Pages" / "CalibrationPage.xaml"
patch(x, 'Text="中等"', 'Text="中（200）"', "强度初始文字")
patch(x, 'Text="低防抖"', 'Text="中（200ms）"', "时长初始文字")
patch(x, 'Minimum="1"\n                                               Maximum="3"\n                                               Value="2"',
      'Minimum="1"\n                                               Maximum="3"\n                                               Value="2"', "强度范围（不变）")
patch(x, 'Value="1"', 'Value="2"', "时长初始值 1->2")
patch(x, 'ValueChanged="OnTuningSliderChanged"', 'ValueChanged="OnHapticSliderChanged"', "强度事件")
patch(x, 'ValueChanged="OnTuningSliderChanged"', 'ValueChanged="OnHapticSliderChanged"', "时长事件")
patch(x, '调节手指动作的整体跟随速率。推荐高精度或普通状态。',
      '按下按键或摇杆时马达的震动强弱：低 / 中 / 高。', "强度说明")
patch(x, '预防手腕微颤造成的手指虚幻抽搐。越强越稳定，但会有细微惯性。',
      '每次震动持续的时间：短 / 中 / 长。只在按下瞬间触发一次。', "时长说明")

# ---------- 2) 代码后置 ----------
c = CTL / "Pages" / "CalibrationPage.xaml.cs"
t = c.read_text(encoding="utf-8")
if "OnHapticSliderChanged" not in t:
    anchor = "    public void SetAdvancedMode(bool enabled)"
    if t.count(anchor) != 1:
        raise SystemExit("cs anchor")
    code = '''    private static readonly int[] HapticDutySteps = { 150, 200, 255 };   // 低 / 中 / 高
    private static readonly int[] HapticPulseSteps = { 150, 200, 250 };  // 短 / 中 / 长

    /// <summary>
    /// 震动强度 / 时长滑块（1~3 三档）→ 映射成 duty / pulse 并通过 UDP 下发。
    /// </summary>
    private void OnHapticSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (HapticSensitivityValueText is null || HapticAntiShakeValueText is null
            || HapticSensitivitySlider is null || HapticAntiShakeSlider is null)
        {
            return;
        }

        var dutyIndex = Math.Clamp((int)Math.Round(HapticSensitivitySlider.Value), 1, 3) - 1;
        var pulseIndex = Math.Clamp((int)Math.Round(HapticAntiShakeSlider.Value), 1, 3) - 1;
        var duty = HapticDutySteps[dutyIndex];
        var pulse = HapticPulseSteps[pulseIndex];

        HapticSensitivityValueText.Text = dutyIndex switch
        {
            0 => $"低（{duty}）",
            2 => $"高（{duty}）",
            _ => $"中（{duty}）",
        };
        HapticAntiShakeValueText.Text = pulseIndex switch
        {
            0 => $"短（{pulse}ms）",
            2 => $"长（{pulse}ms）",
            _ => $"中（{pulse}ms）",
        };

        GetOwnerWindow()?.ApplyHapticSettings(duty, pulse);
    }

'''
    c.write_text(t.replace(anchor, code + anchor, 1), encoding="utf-8")
    print("patched: OnHapticSliderChanged")

# ---------- 3) 后端 ----------
b = CTL / "MainWindow.Backend.cs"
t = b.read_text(encoding="utf-8")
if "ApplyHapticSettings(int duty" not in t:
    anchor = "    public void NotifyRoleEdited(DeviceVm? device)"
    if t.count(anchor) != 1:
        raise SystemExit("backend anchor")
    method = '''    /// <summary>把震动强度/时长通过 UDP 下发给设备（存进设备 NVS）。</summary>
    public void ApplyHapticSettings(int duty, int pulseMs)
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
    }

'''
    b.write_text(t.replace(anchor, method + anchor, 1), encoding="utf-8")
    print("patched: Backend ApplyHapticSettings")
