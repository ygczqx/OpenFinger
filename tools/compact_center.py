from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/CalibrationPage.xaml")
t = p.read_text(encoding="utf-8")
changed = 0
out = []
for line in t.splitlines(keepends=True):
    if 'CompactBtn' in line or ('VerticalAlignment="Top"' in line and 'Margin="8,0,0,0"' in line) or ('VerticalAlignment="Top"' in line and 'Margin="6,0,0,0"' in line) or ('VerticalAlignment="Top"' in line and 'Margin="6,0,10,0"' in line):
        new = line.replace('VerticalAlignment="Top"', 'VerticalAlignment="Center"')
        if new != line:
            changed += 1
        out.append(new)
    else:
        out.append(line)
t = "".join(out)
p.write_text(t, encoding="utf-8")
print("centered indicator rows:", changed)
