from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/ImuPage.xaml")
t = p.read_text(encoding="utf-8")
# 收尾：把多出来的空 StackPanel 起始/结束标签配平（若有多余）
lines = t.splitlines()
# 统计 StackPanel 开闭
opens = sum(1 for l in lines if "<StackPanel" in l and "/>" not in l and "</StackPanel>" not in l)
closes = sum(1 for l in lines if "</StackPanel>" in l)
print("StackPanel 开:", opens, " 闭:", closes)
if opens != closes:
    print("  ✗ 标签不配平，需要修")
else:
    print("  ✓ 标签配平")
