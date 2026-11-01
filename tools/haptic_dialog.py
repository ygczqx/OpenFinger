from pathlib import Path

# ---------- 1) XAML：追踪开关下面加"震动反馈 GPIO" ----------
p = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml")
t = p.read_text(encoding="utf-8")
old = '''                                <ComboBox x:Name="TrackingSwitchComboBox" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,12" />'''
new = '''                                <ComboBox x:Name="TrackingSwitchComboBox" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,12" />

                                <TextBlock Text="震动反馈 GPIO" Style="{StaticResource InputLabelStyle}" Margin="0,0,0,10" />
                                <ComboBox x:Name="HapticComboBox" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,12" />'''
if t.count(old) != 1:
    raise SystemExit("xaml anchor count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: XAML 新增 震动反馈 GPIO")

# ---------- 2) 对话框代码 ----------
p = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml.cs")
t = p.read_text(encoding="utf-8")
old2 = "        ConfigurePinCombo(TrackingSwitchComboBox, switchOptions, vm.FirmwareTrackingSwitchPin);"
if t.count(old2) != 1:
    raise SystemExit("cs anchor count=" + str(t.count(old2)))
new2 = old2 + '''

        // 震动反馈：与按键一样用开关类引脚候选，但"不使用"文案单独一份
        var hapticOptions = switchOptions
            .Select(o => o.Value == -1
                ? new FirmwarePinOption { Value = -1, Label = "不使用震动反馈" }
                : o)
            .ToList();
        ConfigurePinCombo(HapticComboBox, hapticOptions, vm.FirmwareHapticPin);'''
t = t.replace(old2, new2, 1)

old3 = "    public int TrackingSwitchPin => GetSelectedPin(TrackingSwitchComboBox);"
if t.count(old3) != 1:
    raise SystemExit("getter anchor count=" + str(t.count(old3)))
t = t.replace(old3, old3 + "\n    public int HapticPin => GetSelectedPin(HapticComboBox);", 1)
p.write_text(t, encoding="utf-8")
print("patched: 对话框 震动反馈下拉框 + HapticPin 属性")

# ---------- 3) VM 增加 FirmwareHapticPin ----------
p = Path("src/OpenFinger.Control/Core/ViewModels.cs")
t = p.read_text(encoding="utf-8")
old4 = "    public int FirmwareButtonBPin { get; set; } = -1;"
if t.count(old4) != 1:
    raise SystemExit("vm anchor count=" + str(t.count(old4)))
t = t.replace(old4, old4 + "\n    public int FirmwareHapticPin { get; set; } = -1;", 1)
p.write_text(t, encoding="utf-8")
print("patched: VM FirmwareHapticPin")
