from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/CalibrationPage.xaml")
lines = p.read_text(encoding="utf-8").splitlines(keepends=True)

def set_attr(line, attr, value):
    import re
    return re.sub(rf'{attr}="[^"]*"', f'{attr}="{value}"', line, count=1)

# 定位两个滑块
s_start = next(i for i, l in enumerate(lines) if 'x:Name="HapticSensitivitySlider"' in l)
p_start = next(i for i, l in enumerate(lines) if 'x:Name="HapticAntiShakeSlider"' in l)
print("强度滑块行:", s_start+1, " 时长滑块行:", p_start+1)

# 强度：0~255
for i in range(s_start, s_start+10):
    if 'Minimum=' in lines[i]: lines[i] = set_attr(lines[i], 'Minimum', '0')
    if 'Maximum=' in lines[i]: lines[i] = set_attr(lines[i], 'Maximum', '255')
    if 'Value=' in lines[i] and 'ValueChanged' not in lines[i]:
        lines[i] = set_attr(lines[i], 'Value', '200')

# 时长：100~300
for i in range(p_start, p_start+10):
    if 'Minimum=' in lines[i]: lines[i] = set_attr(lines[i], 'Minimum', '100')
    if 'Maximum=' in lines[i]: lines[i] = set_attr(lines[i], 'Maximum', '300')
    if 'Value=' in lines[i] and 'ValueChanged' not in lines[i]:
        lines[i] = set_attr(lines[i], 'Value', '200')

# 初始文字也改掉
for i in range(s_start-14, s_start+12):
    if 'Text="中（200）"' in lines[i]:
        lines[i] = lines[i].replace('Text="中（200）"', 'Text="200"')
for i in range(p_start-14, p_start+12):
    if 'Text="中（200ms）"' in lines[i]:
        lines[i] = lines[i].replace('Text="中（200ms）"', 'Text="200 ms"')

p.write_text("".join(lines), encoding="utf-8")
print("done")
