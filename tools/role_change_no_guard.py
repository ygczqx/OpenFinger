from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml.cs")
t = p.read_text(encoding="utf-8")
old = '''        if (!comboBox.IsKeyboardFocusWithin && !comboBox.IsDropDownOpen)
        {
            return;
        }

        var device = ResolveDevice(sender);
'''
new = '''        // 去掉"必须有键盘焦点/下拉展开"的守卫：原来在鼠标点选、焦点跑到弹层上的瞬间
        // 会被判定为不满足条件而直接 return，导致选了新角色却从没保存过。
        var device = ResolveDevice(sender);
'''
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: 移除 OnDeviceRoleChanged 的焦点守卫")
