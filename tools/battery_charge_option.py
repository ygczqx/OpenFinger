from pathlib import Path

# 1) VM 增加充电检测专用候选
v = Path("src/OpenFinger.Control/Core/ViewModels.cs")
t = v.read_text(encoding="utf-8")
anchor = "    public ObservableCollection<FirmwarePinOption> FirmwareBatteryAdcPinOptions { get; } = new();"
if t.count(anchor) != 1:
    raise SystemExit("vm anchor count=" + str(t.count(anchor)))
t = t.replace(anchor, anchor + "\n    // 充电检测单独一份候选（\"不使用\"文案与摇杆按键区分开）\n    public ObservableCollection<FirmwarePinOption> FirmwareBatteryChargePinOptions { get; } = new();", 1)
v.write_text(t, encoding="utf-8")
print("patched: ViewModels 增加 FirmwareBatteryChargePinOptions")

# 2) 填充充电检测候选
b = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = b.read_text(encoding="utf-8")
old_clear = "            _vm.FirmwareOptionalSwitchPinOptions.Clear();"
if t.count(old_clear) != 1:
    raise SystemExit("clear count=" + str(t.count(old_clear)))
t = t.replace(old_clear, old_clear + "\n            _vm.FirmwareBatteryChargePinOptions.Clear();", 1)

old_no = '_vm.FirmwareOptionalSwitchPinOptions.Add(new FirmwarePinOption { Value = -1, Label = "不使用摇杆按键" });'
if t.count(old_no) != 1:
    raise SystemExit("no count=" + str(t.count(old_no)))
t = t.replace(old_no, old_no + '\n            _vm.FirmwareBatteryChargePinOptions.Add(new FirmwarePinOption { Value = -1, Label = "不使用电池检测" });', 1)

old_pin = '_vm.FirmwareOptionalSwitchPinOptions.Add(new FirmwarePinOption { Value = pin, Label = $"GPIO{pin}" });'
if t.count(old_pin) != 1:
    raise SystemExit("pin count=" + str(t.count(old_pin)))
t = t.replace(old_pin, old_pin + '\n                _vm.FirmwareBatteryChargePinOptions.Add(new FirmwarePinOption { Value = pin, Label = $"GPIO{pin}" });', 1)
b.write_text(t, encoding="utf-8")
print("patched: Backend 填充充电检测候选")

# 3) 对话框：充电检测下拉框改用专用列表
d = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml.cs")
t = d.read_text(encoding="utf-8")
old = "        ConfigurePinCombo(BatteryChargeComboBox, optionalSwitchOptions, vm.FirmwareBatteryChargePin);"
new = "        ConfigurePinCombo(BatteryChargeComboBox, vm.FirmwareBatteryChargePinOptions.ToList(), vm.FirmwareBatteryChargePin);"
if t.count(old) != 1:
    raise SystemExit("dialog count=" + str(t.count(old)))
t = t.replace(old, new, 1)
d.write_text(t, encoding="utf-8")
print("patched: 充电检测下拉框使用专用候选")
