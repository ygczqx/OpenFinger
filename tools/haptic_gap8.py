import re
from pathlib import Path
p = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml")
lines = p.read_text(encoding="utf-8").splitlines(keepends=True)

idx = next(i for i, l in enumerate(lines) if 'x:Name="HapticComboBox"' in l)
cd = next(j for j in range(idx, idx-20, -1) if '<Grid.ColumnDefinitions>' in lines[j])

# 震动反馈段：把两个 16px 间隔改成 8px，让第一列宽度 = (整行-16)/2，与追踪开关完全一致
changed = 0
for k in range(cd, cd+10):
    if 'ColumnDefinition Width="16"' in lines[k]:
        lines[k] = lines[k].replace('ColumnDefinition Width="16"', 'ColumnDefinition Width="8"')
        changed += 1
p.write_text("".join(lines), encoding="utf-8")
print("patched: 间隔 16 -> 8，共", changed, "处")
