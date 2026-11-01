from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")
old = "            _vm.FirmwareImuChannels = imuDialog.ImuChannels;\n"
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, "", 1)
p.write_text(t, encoding="utf-8")
print("patched: 删除遗留的 ImuChannels 赋值")
