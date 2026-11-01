from pathlib import Path
p = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml.cs")
t = p.read_text(encoding="utf-8")

# 1) 改为递增
old = '''            TryAutoSelect(JoystickVryComboBox, vrx - 1);
            TryAutoSelect(JoystickSwComboBox, vrx - 2);'''
new = '''            TryAutoSelect(JoystickVryComboBox, vrx + 1);
            TryAutoSelect(JoystickSwComboBox, vrx + 2);'''
if t.count(old) != 1:
    raise SystemExit("inc anchor count=" + str(t.count(old)))
t = t.replace(old, new, 1)
print("patched: 摇杆改为递增")

# 2) 按键卡片挂事件
old2 = "        ConfigurePinCombo(ButtonAComboBox, buttonPinOptions, vm.FirmwareButtonAPin);"
if t.count(old2) != 1:
    # 尝试找出按钮配置行
    import re
    for line in t.splitlines():
        if "ButtonAComboBox" in line and "ConfigurePinCombo" in line:
            print("找到实际行:", line.strip())
    raise SystemExit("button A anchor count=" + str(t.count(old2)))
new2 = old2 + '''

        // 按键引脚：选了 A 之后，B / 系统键自动顺延（A → B → 系统键，递增）
        if (ButtonAComboBox is not null)
        {
            ButtonAComboBox.SelectionChanged += OnButtonASelectionChanged;
        }
'''
t = t.replace(old2, new2, 1)
print("patched: 按键卡片挂事件")

# 3) 事件实现
anchor = "    private void OnJoystickVrxSelectionChanged"
if t.count(anchor) != 1:
    raise SystemExit("anchor count=" + str(t.count(anchor)))
helper = '''    /// <summary>
    /// 选好 A 按键后自动顺延：B = A+1，系统键 = A+2（候选里存在才设置）。
    /// </summary>
    private void OnButtonASelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressJoystickAutoFill)
        {
            return;
        }

        var a = GetSelectedPin(ButtonAComboBox);
        if (a < 0)
        {
            return;
        }

        _suppressJoystickAutoFill = true;
        try
        {
            TryAutoSelect(ButtonBComboBox, a + 1);
            TryAutoSelect(ButtonSystemComboBox, a + 2);
        }
        finally
        {
            _suppressJoystickAutoFill = false;
        }
    }

'''
t = t.replace(anchor, helper + anchor, 1)
p.write_text(t, encoding="utf-8")
print("patched: OnButtonASelectionChanged")
