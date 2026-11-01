from pathlib import Path
d = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml.cs")
t = d.read_text(encoding="utf-8")
old = "        ConfigurePinCombo(BatteryChargeComboBox, optionalSwitchOptions, vm.FirmwareBatteryChargePin);"
new = '''        // 充电检测的"不使用"文案要与摇杆按键区分开
        var chargeOptions = optionalSwitchOptions
            .Select(o => o.Value == -1
                ? new FirmwarePinOption { Value = -1, Label = "不使用电池检测" }
                : o)
            .ToList();
        ConfigurePinCombo(BatteryChargeComboBox, chargeOptions, vm.FirmwareBatteryChargePin);'''
if t.count(old) != 1:
    raise SystemExit("dialog count=" + str(t.count(old)))
t = t.replace(old, new, 1)
d.write_text(t, encoding="utf-8")
print("patched: 充电检测下拉框文案改为 不使用电池检测")
