from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml")
t = p.read_text(encoding="utf-8")
t = t.replace('<ContextMenu x:Name="WifiHistoryMenu" x:Shared="False">', '<ContextMenu x:Key="WifiHistoryMenu" x:Shared="False">', 1)
p.write_text(t, encoding="utf-8")
print("xaml: x:Key set")

c = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml.cs")
t = c.read_text(encoding="utf-8")
t = t.replace("        var menu = WifiHistoryMenu;\n        menu.Items.Clear();\n",
              "        var menu = (System.Windows.Controls.ContextMenu)FindResource(\"WifiHistoryMenu\");\n        menu.Items.Clear();\n", 1)
c.write_text(t, encoding="utf-8")
print("cs: FindResource used")
