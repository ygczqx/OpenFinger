from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/CalibrationPage.xaml")
lines = p.read_text(encoding="utf-8").splitlines(keepends=True)
idx = next(i for i, l in enumerate(lines) if "手套震动反馈设置" in l)
start = next(j for j in range(idx, idx-6, -1) if lines[j].strip().startswith("<Border"))
# 去掉 Grid.Row="1"（与下面滤波卡片重叠，被盖住了）
if 'Grid.Row="1"' in lines[start]:
    lines[start] = lines[start].replace('<Border Grid.Row="1"', '<Border')
    p.write_text("".join(lines), encoding="utf-8")
    print("patched: 移除震动卡片的 Grid.Row=\"1\"（避免与滤波卡片重叠）")
else:
    print("该行没有 Grid.Row=1")
