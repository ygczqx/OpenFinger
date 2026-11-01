from pathlib import Path
p = Path("src/OpenFinger.Control/Controls/FingerCard.xaml")
t = p.read_text(encoding="utf-8")
old = '''                    <TextBlock Text="{Binding FingerName, RelativeSource={RelativeSource AncestorType=UserControl}}"
                               FontSize="16"
                               FontWeight="Medium"
                               VerticalAlignment="Center"
                               Foreground="{DynamicResource BrushSubText}" />
                    <TextBlock Text="："
                               FontSize="16"
                               FontWeight="Medium"
                               VerticalAlignment="Center"
                               Foreground="{DynamicResource BrushSubText}" />
'''
new = '''                    <TextBlock Text="{Binding FingerName, RelativeSource={RelativeSource AncestorType=UserControl}}"
                               FontSize="13"
                               FontWeight="Medium"
                               VerticalAlignment="Center"
                               Foreground="{DynamicResource BrushSubText}" />
                    <TextBlock Text="："
                               FontSize="13"
                               FontWeight="Medium"
                               VerticalAlignment="Center"
                               Foreground="{DynamicResource BrushSubText}" />
'''
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: name/colon back to 13, value stays 16")
# 自检
import re
for m in re.finditer(r'x:Name="SimpleTextVal"[\s\S]{0,260}?FontSize="(\d+)"', t):
    print("  SimpleTextVal FontSize =", m.group(1))
