import re
from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/CalibrationPage.xaml")
lines = p.read_text(encoding="utf-8").splitlines(keepends=True)

# 定位用户新增的卡片：从"手套震动反馈设置"往上找 <Border
idx = next(i for i, l in enumerate(lines) if "手套震动反馈设置" in l)
start = next(j for j in range(idx, idx-6, -1) if lines[j].strip().startswith("<Border"))
# 找它的结束：从 start 之后第一个 </Border>
end = next(k for k in range(start+1, len(lines)) if lines[k].strip() == "</Border>")
print(f"新卡片范围: {start+1}-{end+1}")

# 1) 补上缺失的 </StackPanel>（在 </Border> 之前）
if lines[end-1].strip() != "</StackPanel>":
    indent = lines[end][:len(lines[end])-len(lines[end].lstrip())]
    lines.insert(end, indent + "</StackPanel>\n")
    end += 1
    print("patched: 补齐缺失的 </StackPanel>")

# 2) 重命名该卡片内的 x:Name，避免与滤波卡片重复
renamed = 0
for k in range(start, end+1):
    if 'x:Name="' in lines[k]:
        def repl(m):
            global renamed
            name = m.group(1)
            if name.startswith("Haptic"):
                return m.group(0)
            renamed += 1
            return f'x:Name="Haptic{name}"'
        lines[k] = re.sub(r'x:Name="([A-Za-z_][A-Za-z0-9_]*)"', repl, lines[k])
print("重命名的控件数:", renamed)

p.write_text("".join(lines), encoding="utf-8")
