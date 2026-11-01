from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/CalibrationPage.xaml")
lines = p.read_text(encoding="utf-8").splitlines(keepends=True)
idx = next(i for i, l in enumerate(lines) if "手套震动反馈设置" in l)
start = next(j for j in range(idx, idx-6, -1) if lines[j].strip().startswith("<Border"))
end = next(k for k in range(start+1, len(lines)) if lines[k].strip() == "</Border>")

# 统计 start..end 之间 StackPanel 的开合
opens = sum(1 for k in range(start, end) if lines[k].strip().startswith("<StackPanel"))
closes = sum(1 for k in range(start, end) if lines[k].strip() == "</StackPanel>")
print("StackPanel 开:", opens, " 合:", closes, " 差值:", opens-closes)

if opens > closes:
    indent = lines[end][:len(lines[end])-len(lines[end].lstrip())]
    for _ in range(opens-closes):
        lines.insert(end, indent + "</StackPanel>\n")
        end += 1
    print("patched: 补齐", opens-closes, "个 </StackPanel>")
p.write_text("".join(lines), encoding="utf-8")
