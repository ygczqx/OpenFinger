import re
from pathlib import Path

b = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = b.read_text(encoding="utf-8")

def insert_after(pattern, addition, label):
    global t
    m = re.search(pattern, t, re.M)
    if not m:
        raise SystemExit(f"{label}: pattern not found")
    if addition.strip() in t:
        print(f"{label}: 已存在，跳过")
        return
    indent = re.match(r"[ \t]*", m.group(0)).group(0)
    t = t[:m.end()] + "\n" + indent + addition + t[m.end():]
    print(f"patched: {label}")

insert_after(r"^[ \t]*FirmwareOptionalSwitchPinOptions\.Clear\(\);[ \t]*$",
             "FirmwareBatteryChargePinOptions.Clear();", "清空充电候选")
insert_after(r'^[ \t]*_vm\.FirmwareOptionalSwitchPinOptions\.Add\(new FirmwarePinOption \{ Value = -1, Label = "不使用摇杆按键" \}\);[ \t]*$',
             '_vm.FirmwareBatteryChargePinOptions.Add(new FirmwarePinOption { Value = -1, Label = "不使用电池检测" });', "充电不使用的文案")
b.write_text(t, encoding="utf-8")

# 对话框
d = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml.cs")
t = d.read_text(encoding="utf-8")
old = "ConfigurePinCombo(BatteryChargeComboBox, optionalSwitchOptions, vm.FirmwareBatteryChargePin);"
new = "ConfigurePinCombo(BatteryChargeComboBox, vm.FirmwareBatteryChargePinOptions.ToList(), vm.FirmwareBatteryChargePin);"
if t.count(old) != 1:
    raise SystemExit("dialog count=" + str(t.count(old)))
t = t.replace(old, new, 1)
d.write_text(t, encoding="utf-8")
print("patched: 充电检测下拉框使用专用候选")
