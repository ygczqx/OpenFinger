"""Add 震动强度 / 震动时间 small dropdowns to the right of 震动反馈 GPIO."""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CTL = ROOT / "src" / "OpenFinger.Control"


def patch(path: Path, old: str, new: str, label: str, optional: bool = False) -> None:
    t = path.read_text(encoding="utf-8")
    if t.count(old) == 0 and optional:
        print("skip:", label)
        return
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    path.write_text(t.replace(old, new, 1), encoding="utf-8")
    print("patched:", label)


# ---------- 1) 配置模型 ----------
patch(CTL / "Core" / "ConfigModels.cs",
      "    public int HapticPin { get; set; } = -1;",
      "    public int HapticPin { get; set; } = -1;\n    public int HapticDuty { get; set; } = -1;\n    public int HapticPulseMs { get; set; } = -1;",
      "ConfigModels")

# ---------- 2) 命令构造 + DTO ----------
p = CTL / "Core" / "FirmwareRuntimeTools.cs"
patch(p,
      '            ["haptic_pin"] = hapticPin.ToString()\n',
      '            ["haptic_pin"] = hapticPin.ToString(),\n            ["haptic_duty"] = hapticDuty.ToString(),\n            ["haptic_pulse_ms"] = hapticPulseMs.ToString()\n',
      "命令字典")
patch(p,
      "        int hapticPin)\n",
      "        int hapticPin,\n        int hapticDuty,\n        int hapticPulseMs)\n",
      "内层签名")
patch(p,
      "            firmwareConfig.HapticPin);",
      "            firmwareConfig.HapticPin,\n            firmwareConfig.HapticDuty,\n            firmwareConfig.HapticPulseMs);",
      "外层调用")
patch(p,
      "    public int HapticPin { get; set; } = -1;",
      "    public int HapticPin { get; set; } = -1;\n    public int HapticDuty { get; set; } = -1;\n    public int HapticPulseMs { get; set; } = -1;",
      "DTO 字段")
patch(p,
      '            HapticPin = GetInt(root, "haptic_pin", -1),',
      '            HapticPin = GetInt(root, "haptic_pin", -1),\n            HapticDuty = GetInt(root, "haptic_duty", -1),\n            HapticPulseMs = GetInt(root, "haptic_pulse_ms", -1),',
      "DTO 解析")

# ---------- 3) VM ----------
patch(CTL / "Core" / "ViewModels.cs",
      "    public int FirmwareHapticPin { get; set; } = -1;",
      "    public int FirmwareHapticPin { get; set; } = -1;\n    public int FirmwareHapticDuty { get; set; } = -1;\n    public int FirmwareHapticPulseMs { get; set; } = -1;",
      "VM")

# ---------- 4) XAML 布局：震动反馈 GPIO 右侧加两个小下拉 ----------
patch(CTL / "FirmwareSetupDialog.xaml",
      '''                                <TextBlock Text="震动反馈 GPIO" Style="{StaticResource InputLabelStyle}" Margin="0,0,0,10" />
                                <ComboBox x:Name="HapticComboBox" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,12" />''',
      '''                                <Grid Margin="0,0,0,12">
                                    <Grid.ColumnDefinitions>
                                        <ColumnDefinition Width="2*" />
                                        <ColumnDefinition Width="10" />
                                        <ColumnDefinition Width="*" />
                                        <ColumnDefinition Width="10" />
                                        <ColumnDefinition Width="*" />
                                    </Grid.ColumnDefinitions>
                                    <StackPanel Grid.Column="0">
                                        <TextBlock Text="震动反馈 GPIO" Style="{StaticResource InputLabelStyle}" Margin="0,0,0,10" />
                                        <ComboBox x:Name="HapticComboBox" Style="{StaticResource SelectInputStyle}" />
                                    </StackPanel>
                                    <StackPanel Grid.Column="2">
                                        <TextBlock Text="震动强度" Style="{StaticResource InputLabelStyle}" FontSize="11" Margin="0,0,0,10" />
                                        <ComboBox x:Name="HapticDutyComboBox" Style="{StaticResource SelectInputStyle}" FontSize="12" />
                                    </StackPanel>
                                    <StackPanel Grid.Column="4">
                                        <TextBlock Text="震动时间" Style="{StaticResource InputLabelStyle}" FontSize="11" Margin="0,0,0,10" />
                                        <ComboBox x:Name="HapticPulseComboBox" Style="{StaticResource SelectInputStyle}" FontSize="12" />
                                    </StackPanel>
                                </Grid>''',
      "XAML 布局")

print("done")
