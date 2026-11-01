from pathlib import Path
c = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml.cs")
t = c.read_text(encoding="utf-8")
old = "        var menu = new System.Windows.Controls.ContextMenu();\n"
if t.count(old) != 1:
    raise SystemExit("ctor count=" + str(t.count(old)))
t = t.replace(old, "        var menu = WifiHistoryMenu;\n        menu.Items.Clear();\n", 1)
c.write_text(t, encoding="utf-8")
print("patched: use WifiHistoryMenu")
print("still using new ContextMenu:", t.count("new System.Windows.Controls.ContextMenu"))
