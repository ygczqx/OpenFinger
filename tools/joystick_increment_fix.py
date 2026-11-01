from pathlib import Path
p = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml.cs")
t = p.read_text(encoding="utf-8")
n1 = t.count("TryAutoSelect(JoystickVryComboBox, vrx - 1);")
n2 = t.count("TryAutoSelect(JoystickSwComboBox, vrx - 2);")
if n1 != 1 or n2 != 1:
    raise SystemExit(f"counts: vry={n1} sw={n2}")
t = t.replace("TryAutoSelect(JoystickVryComboBox, vrx - 1);", "TryAutoSelect(JoystickVryComboBox, vrx + 1);", 1)
t = t.replace("TryAutoSelect(JoystickSwComboBox, vrx - 2);", "TryAutoSelect(JoystickSwComboBox, vrx + 2);", 1)
t = t.replace("// 选了 VRX 之后，VRY / SW 自动\"顺延\"选择相邻引脚（按现有接线习惯：VRX → VRY → SW 递减）",
              "// 选了 VRX 之后，VRY / SW 自动\"顺延\"选择相邻引脚（递增：VRX → VRY → SW）", 1)
t = t.replace("// 选了 VRX 之后，VRY / SW 自动顺延：VRX = VRX-1，SW = VRX-2",
              "// 选了 VRX 之后，VRY / SW 自动顺延（递增）", 1)
p.write_text(t, encoding="utf-8")
print("patched: 摇杆顺延改为递增")
