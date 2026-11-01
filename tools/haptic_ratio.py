import re
from pathlib import Path
p = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml")
lines = p.read_text(encoding="utf-8").splitlines(keepends=True)

# 找到震动反馈 Grid 的 ColumnDefinitions（在 "震动反馈 GPIO" 之前几行）
idx = None
for i, l in enumerate(lines):
    if 'x:Name="HapticComboBox"' in l:
        idx = i
        break
if idx is None:
    raise SystemExit("找不到 HapticComboBox")
# 往上找 <Grid.ColumnDefinitions>
cd = None
for j in range(idx, max(idx-20, -1), -1):
    if '<Grid.ColumnDefinitions>' in lines[j]:
        cd = j
        break
if cd is None:
    raise SystemExit("找不到 ColumnDefinitions")

# 该块里三列改成 2* / * / *
count = 0
for k in range(cd, cd+10):
    if '<ColumnDefinition Width="*" />' in lines[k]:
        count += 1
        if count == 1:
            lines[k] = lines[k].replace('<ColumnDefinition Width="*" />', '<ColumnDefinition Width="2*" />')
        if count == 3:
            break
p.write_text("".join(lines), encoding="utf-8")
print("patched: 第一列 2*（震动反馈占一半），其余各 1/4")
