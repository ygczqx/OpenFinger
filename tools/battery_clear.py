import re
from pathlib import Path
b = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = b.read_text(encoding="utf-8")
m = re.search(r"^([ \t]*)FirmwareOptionalAdcPinOptions\.Clear\(\);[ \t]*$", t, re.M)
if not m:
    print("未找到 Clear 行，跳过")
else:
    ind = m.group(1)
    if "FirmwareBatteryAdcPinOptions.Clear()" not in t:
        t = t[:m.end()] + "\n" + ind + "FirmwareBatteryAdcPinOptions.Clear();" + t[m.end():]
        b.write_text(t, encoding="utf-8")
        print("patched: 清空电池候选")
    else:
        print("已存在 Clear")
