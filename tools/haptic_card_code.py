from pathlib import Path
CTL = Path("src/OpenFinger.Control")

# 1) 代码后置
p = CTL / "Pages" / "CalibrationPage.xaml.cs"
t = p.read_text(encoding="utf-8")
if "OnHapticSliderChanged" not in t:
    anchor = "    public void SetAdvancedMode(bool enabled)"
    if t.count(anchor) != 1:
        raise SystemExit("cs anchor count=" + str(t.count(anchor)))
    code = '''    private static readonly int[] HapticDutySteps = { 150, 200, 255 };   // 低 / 中 / 高
    private static readonly int[] HapticPulseSteps = { 150, 200, 250 };  // 短 / 中 / 长

    /// <summary>
    /// 震动强度 / 时长滑块（1~3 三档）→ 映射成 duty / pulse 并通过 UDP 下发到设备。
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
    p.write_text(t.replace(anchor, code + anchor, 1), encoding="utf-8")
    print("patched: OnHapticSliderChanged")

# 2) 后端
p = CTL / "MainWindow.Backend.cs"
t = p.read_text(encoding="utf-8")
if "ApplyHapticSettings(int duty" not in t:
    anchor2 = "    public void NotifyRoleEdited(DeviceVm? device)"
    if t.count(anchor2) != 1:
        raise SystemExit("backend anchor count=" + str(t.count(anchor2)))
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
    p.write_text(t.replace(anchor2, method + anchor2, 1), encoding="utf-8")
    print("patched: Backend ApplyHapticSettings")
