from pathlib import Path
p = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

rep('<TextBlock Grid.Row="0" Grid.Column="1" Text="SCL"',
    '<TextBlock Grid.Row="0" Grid.Column="1" Text="输入引脚"',
    "表头 SCL -> 输入引脚")

rep('<TextBlock Grid.Row="0" Grid.Column="3" Text="SDA"',
    '<TextBlock Grid.Row="0" Grid.Column="3" Text="共享来源"',
    "表头 SDA -> 共享来源")

p.write_text(t, encoding="utf-8")
print("done")
