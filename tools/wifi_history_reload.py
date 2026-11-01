from pathlib import Path

root = Path(__file__).resolve().parents[1] / "src" / "OpenFinger.Control" / "Pages"

p = root / "DevicesPage.xaml"
t = p.read_text(encoding="utf-8")
old = '                                      SelectionChanged="OnWifiHistorySelected"\n'
new = ('                                      SelectionChanged="OnWifiHistorySelected"\n'
       '                                      DropDownOpened="OnWifiHistoryDropDownOpened"\n')
if t.count(old) != 1:
    raise SystemExit(f"xaml count={t.count(old)}")
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: DevicesPage.xaml")

c = root / "DevicesPage.xaml.cs"
t = c.read_text(encoding="utf-8")
old = "    private void OnWifiHistorySelected(object sender, SelectionChangedEventArgs e)\n"
new = ("    // 每次展开都重新读一次文件，避免\"页面加载后新保存的历史不显示\"。\n"
       "    private void OnWifiHistoryDropDownOpened(object? sender, EventArgs e)\n"
       "    {\n"
       "        ReloadWifiHistory();\n"
       "    }\n"
       "\n"
       "    private void OnWifiHistorySelected(object sender, SelectionChangedEventArgs e)\n")
if t.count(old) != 1:
    raise SystemExit(f"cs count={t.count(old)}")
c.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: DevicesPage.xaml.cs")
