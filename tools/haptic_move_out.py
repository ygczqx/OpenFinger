from pathlib import Path
p = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml")
lines = p.read_text(encoding="utf-8").splitlines(keepends=True)

# 找到震动反馈 Grid 的范围（162-182，1-based）
start = None
for i, l in enumerate(lines):
    if 'x:Name="HapticComboBox"' in l:
        # 往上找 <Grid ...> 起始
        for j in range(i, max(i-6, -1), -1):
            if '<Grid Margin="0,0,0,12">' in lines[j]:
                start = j
                break
        break
if start is None:
    raise SystemExit("找不到震动反馈 Grid 起点")
# 找到配对的 </Grid>
depth = 0
end = None
for k in range(start, len(lines)):
    if '<Grid' in lines[k]:
        depth += lines[k].count('<Grid')
    if '</Grid>' in lines[k]:
        depth -= lines[k].count('</Grid>')
    if depth == 0:
        end = k
        break
if end is None:
    raise SystemExit("找不到震动反馈 Grid 终点")
print(f"取出 {start+1}-{end+1} 行")

block = lines[start:end+1]
# 从原位置删除（同时删掉前面的空行）
del lines[start-1:end+1]

# 找到外层 </Grid>（它在 <StackPanel Grid.Column="2">... 之后）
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

# 重新缩进到外层层级（与 <Grid> 同级）
base_indent = ''
for i, l in enumerate(lines):
    if l.strip() == '<Grid>' and i < outer_end:
        base_indent = l[:len(l)-len(l.lstrip())]
        break
reindented = []
for l in block:
    # 统一去掉 32 空格基准，再加上外层缩进
    stripped = l.lstrip()
    reindented.append(base_indent + stripped)

lines[outer_end+1:outer_end+1] = ['\n'] + reindented
p.write_text("".join(lines), encoding="utf-8")
print(f"已移动到外层 </Grid> 之后（第 {outer_end+2} 行起），现在是整行宽度 ✓")
