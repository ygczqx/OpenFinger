from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")

old = "        _vm.FirmwareButtonBPin = dialog.ButtonBPin;"
if t.count(old) != 1:
    raise SystemExit("vm assign count=" + str(t.count(old)))
t = t.replace(old, old + "\n        _vm.FirmwareHapticPin = dialog.HapticPin;", 1)
print("patched: 对话框 → VM")

old2 = "        ButtonBPin = _vm.FirmwareButtonBPin"
idx = t.find(old2)
if idx < 0:
    raise SystemExit("config build not found")
# 检查是否已经是逗号结尾
after = t[idx+len(old2):idx+len(old2)+5]
if not after.lstrip().startswith(","):
    t = t[:idx+len(old2)] + "," + t[idx+len(old2):]
t = t.replace(old2 + ",", old2 + ",\n        HapticPin = _vm.FirmwareHapticPin", 1)
print("patched: VM → FirmwareConfig")

p.write_text(t, encoding="utf-8")
