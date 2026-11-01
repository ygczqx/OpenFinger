"""Re-apply haptic command plumbing (dict/signature/caller) + dialog code for duty/pulse."""
from pathlib import Path

CTL = Path(__file__).resolve().parents[1] / "src" / "OpenFinger.Control"


def patch(path: Path, old: str, new: str, label: str) -> None:
    t = path.read_text(encoding="utf-8")
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    path.write_text(t.replace(old, new, 1), encoding="utf-8")
    print("patched:", label)


# ---------- 命令构造 ----------
p = CTL / "Core" / "FirmwareRuntimeTools.cs"
patch(p,
      '            ["button_b_pin"] = buttonBPin.ToString()\n',
      '            ["button_b_pin"] = buttonBPin.ToString(),\n'
      '            ["haptic_pin"] = hapticPin.ToString(),\n'
      '            ["haptic_duty"] = hapticDuty.ToString(),\n'
      '            ["haptic_pulse_ms"] = hapticPulseMs.ToString()\n',
      "命令字典")

patch(p,
      "        int buttonBPin)\n",
      "        int buttonBPin,\n        int hapticPin,\n        int hapticDuty,\n        int hapticPulseMs)\n",
      "内层签名")

patch(p,
      "            firmwareConfig.ButtonBPin);",
      "            firmwareConfig.ButtonBPin,\n"
      "            firmwareConfig.HapticPin,\n"
      "            firmwareConfig.HapticDuty,\n"
      "            firmwareConfig.HapticPulseMs);",
      "外层调用")

patch(p,
      "    public int HapticPin { get; set; } = -1;",
      "    public int HapticPin { get; set; } = -1;\n"
      "    public int HapticDuty { get; set; } = -1;\n"
      "    public int HapticPulseMs { get; set; } = -1;",
      "DTO 字段")

patch(p,
      '            HapticPin = GetInt(root, "haptic_pin", -1),',
      '            HapticPin = GetInt(root, "haptic_pin", -1),\n'
      '            HapticDuty = GetInt(root, "haptic_duty", -1),\n'
      '            HapticPulseMs = GetInt(root, "haptic_pulse_ms", -1),',
      "DTO 解析")

# ---------- 对话框：两个下拉框 + 自动切"中" ----------
p = CTL / "FirmwareSetupDialog.xaml.cs"
patch(p,
      "        ConfigurePinCombo(HapticComboBox, hapticOptions, vm.FirmwareHapticPin);",
      "        ConfigurePinCombo(HapticComboBox, hapticOptions, vm.FirmwareHapticPin);\n"
      "\n"
      "        // 震动强度 / 时间：默认\"不使用\"，选中引脚后自动切到\"中\"\n"
      "        var hapticDutyOptions = new List<FirmwarePinOption>\n"
      "        {\n"
      '            new() { Value = -1, Label = "不使用" },\n'
      '            new() { Value = 150, Label = "低" },\n'
      '            new() { Value = 200, Label = "中" },\n'
      '            new() { Value = 255, Label = "高" },\n'
      "        };\n"
      "        var hapticPulseOptions = new List<FirmwarePinOption>\n"
      "        {\n"
      '            new() { Value = -1, Label = "不使用" },\n'
      '            new() { Value = 150, Label = "短" },\n'
      '            new() { Value = 200, Label = "中" },\n'
      '            new() { Value = 250, Label = "长" },\n'
      "        };\n"
      "        ConfigurePinCombo(HapticDutyComboBox, hapticDutyOptions, vm.FirmwareHapticDuty);\n"
      "        ConfigurePinCombo(HapticPulseComboBox, hapticPulseOptions, vm.FirmwareHapticPulseMs);\n"
      "\n"
      "        if (HapticComboBox is not null)\n"
      "        {\n"
      "            HapticComboBox.SelectionChanged += OnHapticPinChanged;\n"
      "        }",
      "对话框下拉框")

patch(p,
      "    public int HapticPin => GetSelectedPin(HapticComboBox);",
      "    public int HapticPin => GetSelectedPin(HapticComboBox);\n"
      "\n"
      "    public int HapticDuty => GetSelectedPin(HapticDutyComboBox);\n"
      "\n"
      "    public int HapticPulseMs => GetSelectedPin(HapticPulseComboBox);\n"
      "\n"
      "    /// <summary>\n"
      "    /// 指定了震动反馈引脚后，强度与时间自动切到\"中\"（200 / 200）。\n"
      "    /// </summary>\n"
      "    private void OnHapticPinChanged(object sender, SelectionChangedEventArgs e)\n"
      "    {\n"
      "        if (_suppressJoystickAutoFill)\n"
      "        {\n"
      "            return;\n"
      "        }\n"
      "\n"
      "        if (GetSelectedPin(HapticComboBox) < 0)\n"
      "        {\n"
      "            return;\n"
      "        }\n"
      "\n"
      "        _suppressJoystickAutoFill = true;\n"
      "        try\n"
      "        {\n"
      "            if (GetSelectedPin(HapticDutyComboBox) < 0)\n"
      "            {\n"
      "                HapticDutyComboBox.SelectedValue = 200;\n"
      "            }\n"
      "\n"
      "            if (GetSelectedPin(HapticPulseComboBox) < 0)\n"
      "            {\n"
      "                HapticPulseComboBox.SelectedValue = 200;\n"
      "            }\n"
      "        }\n"
      "        finally\n"
      "        {\n"
      "            _suppressJoystickAutoFill = false;\n"
      "        }\n"
      "    }",
      "对话框属性+自动切中")

# ---------- Backend 搬运 ----------
p = CTL / "MainWindow.Backend.cs"
patch(p,
      "        _vm.FirmwareHapticPin = dialog.HapticPin;",
      "        _vm.FirmwareHapticPin = dialog.HapticPin;\n"
      "        _vm.FirmwareHapticDuty = dialog.HapticDuty;\n"
      "        _vm.FirmwareHapticPulseMs = dialog.HapticPulseMs;",
      "Backend dialog->vm")

patch(p,
      "        HapticPin = _vm.FirmwareHapticPin",
      "        HapticPin = _vm.FirmwareHapticPin,\n"
      "        HapticDuty = _vm.FirmwareHapticDuty,\n"
      "        HapticPulseMs = _vm.FirmwareHapticPulseMs",
      "Backend vm->config")

print("done")
