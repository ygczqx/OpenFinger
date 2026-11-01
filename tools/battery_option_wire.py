from pathlib import Path

# 1) 对话框：电池下拉框改用电池专用候选
d = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml.cs")
t = d.read_text(encoding="utf-8")
old = "        ConfigurePinCombo(BatteryAdcComboBox, optionalAdcOptions, vm.FirmwareBatteryAdcPin);"
new = "        ConfigurePinCombo(BatteryAdcComboBox, vm.FirmwareBatteryAdcPinOptions.ToList(), vm.FirmwareBatteryAdcPin);"
if t.count(old) != 1:
    raise SystemExit("dialog count=" + str(t.count(old)))
t = t.replace(old, new, 1)
d.write_text(t, encoding="utf-8")
print("patched: 电池下拉框使用专用候选列表")

# 2) 重建候选前也要清空电池列表
b = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = b.read_text(encoding="utf-8")
old2 = "            _vm.FirmwareOptionalAdcPinOptions.Clear();"
if t.count(old2) != 1:
    raise SystemExit("clear count=" + str(t.count(old2)))
t = t.replace(old2, old2 + "\n            _vm.FirmwareBatteryAdcPinOptions.Clear();", 1)
b.write_text(t, encoding="utf-8")
print("patched: 重建时清空电池候选")
