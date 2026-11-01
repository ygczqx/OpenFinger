from pathlib import Path

# 1) VM 增加电池专用候选列表
v = Path("src/OpenFinger.Control/Core/ViewModels.cs")
t = v.read_text(encoding="utf-8")
anchor = "    public ObservableCollection<FirmwarePinOption> FirmwareOptionalAdcPinOptions { get; } = new();"
if t.count(anchor) != 1:
    raise SystemExit("vm anchor count=" + str(t.count(anchor)))
t = t.replace(anchor, anchor + "\n    // 电池检测单独一份候选（\"不使用\"的文案不同，避免出现\"不使用摇杆轴\"）\n    public ObservableCollection<FirmwarePinOption> FirmwareBatteryAdcPinOptions { get; } = new();", 1)
v.write_text(t, encoding="utf-8")
print("patched: ViewModels 增加 FirmwareBatteryAdcPinOptions")

# 2) 填充电池专用列表
b = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = b.read_text(encoding="utf-8")
old = '_vm.FirmwareOptionalAdcPinOptions.Add(new FirmwarePinOption { Value = -1, Label = "不使用摇杆轴" });'
if t.count(old) != 1:
    raise SystemExit("backend anchor count=" + str(t.count(old)))
t = t.replace(old, old + '\n            _vm.FirmwareBatteryAdcPinOptions.Add(new FirmwarePinOption { Value = -1, Label = "不使用电池检测" });', 1)

# 电池候选的其余引脚与可选 ADC 列表一致
old2 = "_vm.FirmwareOptionalAdcPinOptions.Add(new FirmwarePinOption { Value = pin, Label = $\"GPIO{pin}\" });"
if t.count(old2) == 1:
    t = t.replace(old2, old2 + '\n                _vm.FirmwareBatteryAdcPinOptions.Add(new FirmwarePinOption { Value = pin, Label = $"GPIO{pin}" });', 1)
    print("patched: 电池候选同步引脚")
b.write_text(t, encoding="utf-8")
print("patched: Backend 填充电池候选")
