from pathlib import Path
p = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml.cs")
t = p.read_text(encoding="utf-8")
if "private void OnButtonASelectionChanged" in t:
    print("已存在")
else:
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
    print("patched: 添加 OnButtonASelectionChanged")
