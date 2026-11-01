import re
from pathlib import Path
p = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml")
lines = p.read_text(encoding="utf-8").splitlines(keepends=True)

start = None
for i, l in enumerate(lines):
    if 'x:Name="HapticComboBox"' in l:
        for j in range(i, max(i-16, -1), -1):
            if lines[j].strip() == '<Grid Margin="0,0,0,12">':
                start = j
                break
        break
if start is None:
    raise SystemExit("找不到震动反馈 Grid 起点")

depth = 0
end = None
for k in range(start, len(lines)):
    depth += len(re.findall(r"<Grid[\s>]", lines[k]))
    depth -= lines[k].count("</Grid>")
    if depth == 0:
        end = k
        break
if end is None:
    raise SystemExit("找不到震动反馈 Grid 终点")
print(f"取出 {start+1}-{end+1} 行（共 {end-start+1} 行）")

block = lines[start:end+1]
del lines[start:end+1]

outer_end = None
for i, l in enumerate(lines):
    if 'x:Name="TrackingModeComboBox"' in l:
        for k in range(i, min(i+6, len(lines))):
            if lines[k].strip() == '</Grid>':
                outer_end = k
                break
        break
if outer_end is None:
    raise SystemExit("找不到外层 </Grid>")

base_indent = ''
for i, l in enumerate(lines[:outer_end]):
    if l.strip() == '<Grid>':
        base_indent = l[:len(l)-len(l.lstrip())]
reindented = [base_indent + l.lstrip() for l in block]
lines[outer_end+1:outer_end+1] = ['\n'] + reindented
p.write_text("".join(lines), encoding="utf-8")
print("已移动：震动反馈现在独占整行 ✓")
