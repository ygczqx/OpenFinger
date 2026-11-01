from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml")
t = p.read_text(encoding="utf-8")
old = '<Border x:Name="DeviceCard" Style="{StaticResource CardBorderStyle}" Padding="18,16" CornerRadius="16">'
new = '<Border x:Name="DeviceCard" Style="{StaticResource CardBorderStyle}" Padding="18,16" CornerRadius="16" Effect="{x:Null}">'
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: DeviceCard Effect=None (方案A)")
