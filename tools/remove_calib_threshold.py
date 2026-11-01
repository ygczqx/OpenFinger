from pathlib import Path
p = Path("src/OpenFinger.Control/HandCalibrationDialog.xaml.cs")
t = p.read_text(encoding="utf-8")
import re
m = re.search(r"(const\s+int\s+QuickMinDeltaRaw\s*=\s*)(\d+)(;)", t)
if not m:
    raise SystemExit("QuickMinDeltaRaw definition not found")
print("before:", m.group(0))
t = t[:m.start()] + m.group(1) + "0" + m.group(3) + t[m.end():]
# 注释说明为什么是 0
t = t.replace("const int QuickMinDeltaRaw = 0;",
              "// 有效性阈值已取消：只要采到伸直/弯曲两个值就保存（差值为 0 也接受）。\n    const int QuickMinDeltaRaw = 0;", 1)
p.write_text(t, encoding="utf-8")
print("after: QuickMinDeltaRaw = 0")
