from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/CalibrationPage.xaml")
lines = p.read_text(encoding="utf-8").splitlines(keepends=True)

# 1) 在 RowDefinitions 里加一行（变成 5 行）
rd = next(i for i, l in enumerate(lines) if '</Grid.RowDefinitions>' in l)
indent = lines[rd][:len(lines[rd])-len(lines[rd].lstrip())]
lines.insert(rd, indent + '<RowDefinition Height="Auto" />\n')
print("新增一行 RowDefinition")

# 2) 从下往上挪行号（避免覆盖）
for old, new in ((3, 4), (2, 3), (1, 2)):
    pat = f'<Border Grid.Row="{old}"'
    idx = next((i for i, l in enumerate(lines) if pat in l), None)
    if idx is None:
        raise SystemExit(f"找不到 Grid.Row=\"{old}\"")
    lines[idx] = lines[idx].replace(pat, f'<Border Grid.Row="{new}"')
    print(f"Grid.Row {old} -> {new}")

# 3) 震动卡片放到 Row 1
hidx = next(i for i, l in enumerate(lines) if '手套震动反馈设置' in l)
sidx = next(j for j in range(hidx, hidx-6, -1) if lines[j].strip().startswith('<Border'))
lines[sidx] = lines[sidx].replace('<Border Style="{StaticResource CardBorderStyle}"',
                                  '<Border Grid.Row="1" Style="{StaticResource CardBorderStyle}"', 1)
print("震动卡片 -> Grid.Row=1")

p.write_text("".join(lines), encoding="utf-8")
