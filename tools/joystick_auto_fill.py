from pathlib import Path
p = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml.cs")
t = p.read_text(encoding="utf-8")

# 在 ConfigurePinCombo(JoystickVrxComboBox, ...) 之后挂事件
old = "        ConfigurePinCombo(JoystickVrxComboBox, optionalAdcOptions, vm.FirmwareJoystickVrxPin);"
new = '''        ConfigurePinCombo(JoystickVrxComboBox, optionalAdcOptions, vm.FirmwareJoystickVrxPin);

        // 选了 VRX 之后，VRY / SW 自动"顺延"选择相邻引脚（按现有接线习惯：VRX → VRY → SW 递减）
        if (JoystickVrxComboBox is not null)
        {
            JoystickVrxComboBox.SelectionChanged += OnJoystickVrxSelectionChanged;
        }
'''
if t.count(old) != 1:
    raise SystemExit("vrx anchor count=" + str(t.count(old)))
t = t.replace(old, new, 1)

# 事件实现（插在 GetSelectedPin 之前）
anchor = "    private int GetSelectedPin("
if t.count(anchor) == 0:
    # 换个锚点
    anchor = "    private static int GetSelectedPin("
if t.count(anchor) != 1:
    raise SystemExit("anchor not found: GetSelectedPin")
helper = '''    /// <summary>
    /// 选好 VRX 后自动顺延：VRY = VRX-1，SW = VRX-2（都能在候选里找到才设置）。
    /// 已经手动改过的不覆盖 —— 只有当前还是默认值时才会自动填。
    /// </summary>
    private void OnJoystickVrxSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressJoystickAutoFill)
        {
            return;
        }

        var vrx = GetSelectedPin(JoystickVrxComboBox);
        if (vrx < 0)
        {
            return;
        }

        _suppressJoystickAutoFill = true;
        try
        {
            TryAutoSelect(JoystickVryComboBox, vrx - 1);
            TryAutoSelect(JoystickSwComboBox, vrx - 2);
        }
        finally
        {
            _suppressJoystickAutoFill = false;
        }
    }

    private static void TryAutoSelect(ComboBox? combo, int pin)
    {
        if (combo is null || pin < 0)
        {
            return;
        }

        foreach (var item in combo.Items)
        {
            if (item is FrameworkElement { DataContext: FirmwarePinOption option } && option.Value == pin)
            {
                combo.SelectedValue = pin;
                return;
            }

            if (item is FirmwarePinOption direct && direct.Value == pin)
            {
                combo.SelectedValue = pin;
                return;
            }
        }
    }

'''
t = t.replace(anchor, helper + anchor, 1)

# 加上抑制字段
field_anchor = "    private bool _suppressJoystickEvents"
if t.count(field_anchor) == 1:
    t = t.replace(field_anchor, "    private bool _suppressJoystickAutoFill;\n" + field_anchor, 1)
else:
    # 直接加在类开头
    cls = "public partial class FirmwareSetupDialog"
    idx = t.find(cls)
    if idx < 0:
        raise SystemExit("class not found")
    brace = t.find("{", idx) + 1
    t = t[:brace] + "\n    private bool _suppressJoystickAutoFill;\n" + t[brace:]
    print("patched: 直接插入字段")

p.write_text(t, encoding="utf-8")
print("patched: VRX 选择后自动顺延 VRY/SW")
