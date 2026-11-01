from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml")
t = p.read_text(encoding="utf-8")
s = t.find('Effect="{x:Null}"')
if s < 0:
    raise SystemExit("no Effect=x:Null found")
t = t[:s] + t[s+len('Effect="{x:Null}"'):]
# 清理可能留下的双空格
t = t.replace('CornerRadius="16"  >', 'CornerRadius="16">').replace('CornerRadius="16" >', 'CornerRadius="16">')
p.write_text(t, encoding="utf-8")
print("reverted: DeviceCard 的 Effect=Null 已移除")
