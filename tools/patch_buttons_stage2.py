"""Stage 2: add three optional button pins (system / A / B) to the flash dialog.

Rules honoured:
  * candidates are the same switch-capable list as other switch pins (so IO11/12/13 appear),
  * -1 renders as "不使用按键" and means "not wired",
and everything is validated with explicit anchors so a mismatch aborts without writing.
"""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CTL = ROOT / "src" / "OpenFinger.Control"

VM = CTL / "Core" / "ViewModels.cs"
BACKEND = CTL / "MainWindow.Backend.cs"
DIALOG_XAML = CTL / "FirmwareSetupDialog.xaml"
DIALOG_CS = CTL / "FirmwareSetupDialog.xaml.cs"
TOOLS = CTL / "Core" / "FirmwareRuntimeTools.cs"
CATALOG = CTL / "FirmwareCatalogServices.cs"


def must_replace(text: str, anchor: str, replacement: str, label: str) -> str:
    n = text.count(anchor)
    if n != 1:
        raise SystemExit(f"[{label}] anchor count={n} (want 1): {anchor[:70]!r}")
    return text.replace(anchor, replacement, 1)


files = {}

# ---------- 1) ViewModel collection ----------
vm = VM.read_text(encoding="utf-8")
vm = must_replace(
    vm,
    "    public ObservableCollection<FirmwarePinOption> FirmwareOptionalSwitchPinOptions { get; } = new();\n",
    "    public ObservableCollection<FirmwarePinOption> FirmwareOptionalSwitchPinOptions { get; } = new();\n"
    "    public ObservableCollection<FirmwarePinOption> FirmwareButtonPinOptions { get; } = new();\n",
    "vm-collection",
)
files[VM] = vm

# ---------- 2) populate it next to the other switch options ----------
backend = BACKEND.read_text(encoding="utf-8")
backend = must_replace(
    backend,
    '        _vm.FirmwareOptionalSwitchPinOptions.Add(new FirmwarePinOption { Value = -1, Label = "不使用摇杆按键" });\n'
    "        foreach (var pin in definition.TrackingSwitchPins.Where(pin => pin >= 0))\n"
    "        {\n"
    '            _vm.FirmwareOptionalSwitchPinOptions.Add(new FirmwarePinOption { Value = pin, Label = $"GPIO{pin}" });\n'
    "        }\n",
    '        _vm.FirmwareOptionalSwitchPinOptions.Add(new FirmwarePinOption { Value = -1, Label = "不使用摇杆按键" });\n'
    "        foreach (var pin in definition.TrackingSwitchPins.Where(pin => pin >= 0))\n"
    "        {\n"
    '            _vm.FirmwareOptionalSwitchPinOptions.Add(new FirmwarePinOption { Value = pin, Label = $"GPIO{pin}" });\n'
    "        }\n"
    "\n"
    "        // 三个独立按键：候选与其它开关类引脚一致（含 GPIO11/12/13 / 48），-1 表示“不使用按键”。\n"
    "        _vm.FirmwareButtonPinOptions.Clear();\n"
    '        _vm.FirmwareButtonPinOptions.Add(new FirmwarePinOption { Value = -1, Label = "不使用按键" });\n'
    "        foreach (var pin in definition.TrackingSwitchPins.Where(pin => pin >= 0))\n"
    "        {\n"
    '            _vm.FirmwareButtonPinOptions.Add(new FirmwarePinOption { Value = pin, Label = $"GPIO{pin}" });\n'
    "        }\n",
    "backend-fill",
)
files[BACKEND] = backend

# ---------- 3) dialog XAML: new block after the joystick border ----------
xaml = DIALOG_XAML.read_text(encoding="utf-8")
anchor_text = 'Text="常见摇杆模块会输出 VRX、VRY、SW 三路信号；没有接摇杆时保持“不使用”即可。"'
pos = xaml.find(anchor_text)
if pos < 0:
    raise SystemExit("[dialog-xaml] joystick hint text not found")
close = xaml.find("</Border>", pos)
if close < 0:
    raise SystemExit("[dialog-xaml] closing Border not found after joystick hint")
insert_at = close + len("</Border>")
block = """

                        <Border BorderBrush="{DynamicResource BrushBorder}"
                                BorderThickness="1"
                                Background="{DynamicResource BrushInputReadonly}"
                                CornerRadius="10"
                                Padding="12"
                                Margin="0,14,0,0">
                            <StackPanel>
                                <TextBlock Text="按键引脚（可选）" Style="{StaticResource InputLabelStyle}" Margin="0,0,0,10" />
                                <Grid>
                                    <Grid.ColumnDefinitions>
                                        <ColumnDefinition Width="*" />
                                        <ColumnDefinition Width="16" />
                                        <ColumnDefinition Width="*" />
                                    </Grid.ColumnDefinitions>

                                    <StackPanel Grid.Column="0">
                                        <TextBlock Text="系统按键" Style="{StaticResource InputLabelStyle}" />
                                        <ComboBox x:Name="ButtonSystemComboBox" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,12" />
                                        <TextBlock Text="A 按键（左手 X）" Style="{StaticResource InputLabelStyle}" />
                                        <ComboBox x:Name="ButtonAComboBox" Style="{StaticResource SelectInputStyle}" />
                                    </StackPanel>

                                    <StackPanel Grid.Column="2">
                                        <TextBlock Text="B 按键（左手 Y）" Style="{StaticResource InputLabelStyle}" />
                                        <ComboBox x:Name="ButtonBComboBox" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,8" />
                                        <TextBlock Text="三个按键都接在 GND 与所选 GPIO 之间（内部上拉，低电平为按下）；不接就选“不使用按键”。"
                                                   Foreground="{DynamicResource BrushSubText}"
                                                   FontSize="12.5"
                                                   TextWrapping="Wrap" />
                                    </StackPanel>
                                </Grid>
                            </StackPanel>
                        </Border>"""
xaml = xaml[:insert_at] + block + xaml[insert_at:]
files[DIALOG_XAML] = xaml

# ---------- 4) dialog code-behind ----------
cs = DIALOG_CS.read_text(encoding="utf-8")
cs = must_replace(
    cs,
    "        var trackingModes = vm.FirmwareTrackingSwitchModes.ToList();\n",
    "        var trackingModes = vm.FirmwareTrackingSwitchModes.ToList();\n"
    "        var buttonOptions = vm.FirmwareButtonPinOptions.ToList();\n",
    "dialog-options",
)
cs = must_replace(
    cs,
    "        ConfigurePinCombo(BatteryChargeComboBox, optionalSwitchOptions, vm.FirmwareBatteryChargePin);\n",
    "        ConfigurePinCombo(BatteryChargeComboBox, optionalSwitchOptions, vm.FirmwareBatteryChargePin);\n"
    "        // 三个独立按键默认“不使用按键”，由用户在本次刷写时选择。\n"
    "        ConfigurePinCombo(ButtonSystemComboBox, buttonOptions, -1);\n"
    "        ConfigurePinCombo(ButtonAComboBox, buttonOptions, -1);\n"
    "        ConfigurePinCombo(ButtonBComboBox, buttonOptions, -1);\n",
    "dialog-configure",
)
cs = must_replace(
    cs,
    "    public int BatteryChargePin => GetSelectedPin(BatteryChargeComboBox);\n",
    "    public int BatteryChargePin => GetSelectedPin(BatteryChargeComboBox);\n"
    "    public int ButtonSystemPin => GetSelectedPin(ButtonSystemComboBox);\n"
    "    public int ButtonAPin => GetSelectedPin(ButtonAComboBox);\n"
    "    public int ButtonBPin => GetSelectedPin(ButtonBComboBox);\n",
    "dialog-properties",
)
validation = '''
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

'''
cs = must_replace(
    cs,
    '            return "充电检测 GPIO 不能和已有手指、摇杆、电池或追踪开关 GPIO 重复。";\n        }\n',
    '            return "充电检测 GPIO 不能和已有手指、摇杆、电池或追踪开关 GPIO 重复。";\n        }\n' + validation,
    "dialog-validation",
)
files[DIALOG_CS] = cs

# ---------- 5) FirmwareConfig model ----------
cat = CATALOG.read_text(encoding="utf-8")
cat = must_replace(
    cat,
    '    [JsonPropertyName("battery_charge_pin")]\n',
    '    [JsonPropertyName("button_system_pin")]\n'
    "    public int ButtonSystemPin { get; set; } = -1;\n"
    "\n"
    '    [JsonPropertyName("button_a_pin")]\n'
    "    public int ButtonAPin { get; set; } = -1;\n"
    "\n"
    '    [JsonPropertyName("button_b_pin")]\n'
    "    public int ButtonBPin { get; set; } = -1;\n"
    "\n"
    '    [JsonPropertyName("battery_charge_pin")]\n',
    "catalog-model",
)
files[CATALOG] = cat

# ---------- 6) serial command ----------
tools = TOOLS.read_text(encoding="utf-8")
tools = must_replace(
    tools,
    "            firmwareConfig.BatteryAdcPin,\n            firmwareConfig.BatteryChargePin);\n",
    "            firmwareConfig.BatteryAdcPin,\n"
    "            firmwareConfig.BatteryChargePin,\n"
    "            firmwareConfig.ButtonSystemPin,\n"
    "            firmwareConfig.ButtonAPin,\n"
    "            firmwareConfig.ButtonBPin);\n",
    "tools-call",
)
tools = must_replace(
    tools,
    "        int batteryAdcPin,\n        int batteryChargePin)\n",
    "        int batteryAdcPin,\n"
    "        int batteryChargePin,\n"
    "        int buttonSystemPin,\n"
    "        int buttonAPin,\n"
    "        int buttonBPin)\n",
    "tools-signature",
)
tools = must_replace(
    tools,
    '            ["battery_charge_pin"] = batteryChargePin.ToString()\n',
    '            ["battery_charge_pin"] = batteryChargePin.ToString(),\n'
    '            ["button_system_pin"] = buttonSystemPin.ToString(),\n'
    '            ["button_a_pin"] = buttonAPin.ToString(),\n'
    '            ["button_b_pin"] = buttonBPin.ToString()\n',
    "tools-keys",
)
files[TOOLS] = tools

for path, content in files.items():
    path.write_text(content, encoding="utf-8")
    print("patched:", path.relative_to(ROOT))
