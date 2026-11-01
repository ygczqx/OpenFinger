from pathlib import Path
c = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml.cs")
t = c.read_text(encoding="utf-8")
t = t.replace("        Loaded += (_, _) => ReloadWifiHistory();\n", "")
t = t.replace("var menu = new ContextMenu();", "var menu = new System.Windows.Controls.ContextMenu();")
t = t.replace("menu.Items.Add(new MenuItem", "menu.Items.Add(new System.Windows.Controls.MenuItem")
t = t.replace("var item = new MenuItem", "var item = new System.Windows.Controls.MenuItem")
c.write_text(t, encoding="utf-8")
for bad in ("ReloadWifiHistory", "new ContextMenu(", "new MenuItem"):
    n = t.count(bad)
    print("%-22s 残留 %d" % (bad, n))
