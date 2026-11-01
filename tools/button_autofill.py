from pathlib import Path
p = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml.cs")
t = p.read_text(encoding="utf-8")

# 1) 在 ConfigurePinCombo(ButtonAComboBox, ...) 之后挂事件
old = "        ConfigurePinCombo(ButtonAComboBox, buttonOptions, -1);"
if t.count(old) != 1:
    raise SystemExit("button anchor count=" + str(t.count(old)))
new = old + '''

        // 按键引脚：选了 A 之后，B / 系统键自动顺延（A → B → 系统键，递增）
        if (ButtonAComboBox is not null)
        {
            ButtonAComboBox.SelectionChanged += OnButtonASelectionChanged;
        }
'''
t = t.replace(old, new, 1)
print("patched: 按键卡片挂事件")

# 2) 事件实现
if "OnButtonASelectionChanged" not in t:
    anchor = "    private void OnJoystickVrxSelectionChanged"
    if t.count(anchor) != 1:
        raise SystemExit("handler anchor count=" + str(t.count(anchor)))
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
    print("patched: OnButtonASelectionChanged")

p.write_text(t, encoding="utf-8")
