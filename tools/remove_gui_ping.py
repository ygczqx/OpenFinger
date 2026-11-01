from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")

old = '''        _refreshTimer.Tick += async (_, _) =>
        {
            await RefreshDevicesAsync();
            PingDevices();
        };'''
new = '''        _refreshTimer.Tick += async (_, _) => await RefreshDevicesAsync();'''
if t.count(old) != 1:
    raise SystemExit("tick count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: 去掉 GUI 周期心跳")
