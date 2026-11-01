from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/CalibrationPage.xaml")
lines = p.read_text(encoding="utf-8").splitlines(keepends=True)
changed = 0
for i, line in enumerate(lines):
    if 'x:Name="CompactBtn' in line:
        for j in range(i - 1, max(i - 4, -1), -1):
            if '<StackPanel' in lines[j]:
                if 'VerticalAlignment="Top"' in lines[j]:
                    lines[j] = lines[j].replace('VerticalAlignment="Top"', 'VerticalAlignment="Bottom"')
                    changed += 1
                break
p.write_text("".join(lines), encoding="utf-8")
print("bottom-aligned indicator rows:", changed)
for i, line in enumerate(lines):
    if 'x:Name="CompactBtnLeftX"' in line or 'x:Name="CompactBtnRightA"' in line:
        print("  prev:", lines[i-1].strip())
