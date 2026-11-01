from pathlib import Path
c = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml.cs")
t = c.read_text(encoding="utf-8")
old = '        var menu = (System.Windows.Controls.ContextMenu)FindResource("WifiHistoryMenu");\n        menu.Items.Clear();\n'
new = '''        // 资源定义在表单那个 Grid 里，必须从按钮往上找；找不到就退回普通菜单，绝不能让点击崩掉。
        System.Windows.Controls.ContextMenu menu;
        try
        {
            menu = (System.Windows.Controls.ContextMenu)WifiHistoryButton.FindResource("WifiHistoryMenu");
        }
        catch
        {
            menu = new System.Windows.Controls.ContextMenu();
        }

        menu.Items.Clear();
'''
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
c.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: safe resource lookup")
