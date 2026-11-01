from pathlib import Path
CTL = Path("src/OpenFinger.Control")

# 1) VM 两个属性
p = CTL / "Core" / "ViewModels.cs"
t = p.read_text(encoding="utf-8")
old = "    public int FirmwareHapticPin { get; set; } = -1;"
if t.count(old) != 1:
    raise SystemExit("vm count=" + str(t.count(old)))
if "FirmwareHapticDuty" not in t:
    t = t.replace(old, old + "\n    public int FirmwareHapticDuty { get; set; } = -1;\n    public int FirmwareHapticPulseMs { get; set; } = -1;", 1)
    p.write_text(t, encoding="utf-8")
    print("patched: VM FirmwareHapticDuty / FirmwareHapticPulseMs")

# 2) XAML 布局
p = CTL / "FirmwareSetupDialog.xaml"
t = p.read_text(encoding="utf-8")
old2 = '''                                <TextBlock Text="震动反馈 GPIO" Style="{StaticResource InputLabelStyle}" Margin="0,0,0,10" />
                                <ComboBox x:Name="HapticComboBox" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,12" />'''
new2 = '''                                <Grid Margin="0,0,0,12">
                                    <Grid.ColumnDefinitions>
                                        <ColumnDefinition Width="2*" />
                                        <ColumnDefinition Width="10" />
                                        <ColumnDefinition Width="*" />
                                        <ColumnDefinition Width="10" />
                                        <ColumnDefinition Width="*" />
                                    </Grid.ColumnDefinitions>
                                    <StackPanel Grid.Column="0">
                                        <TextBlock Text="震动反馈 GPIO" Style="{StaticResource InputLabelStyle}" Margin="0,0,0,10" />
                                        <ComboBox x:Name="HapticComboBox" Style="{StaticResource SelectInputStyle}" />
                                    </StackPanel>
                                    <StackPanel Grid.Column="2">
                                        <TextBlock Text="震动强度" Style="{StaticResource InputLabelStyle}" FontSize="11" Margin="0,0,0,10" />
                                        <ComboBox x:Name="HapticDutyComboBox" Style="{StaticResource SelectInputStyle}" FontSize="12" />
                                    </StackPanel>
                                    <StackPanel Grid.Column="4">
                                        <TextBlock Text="震动时间" Style="{StaticResource InputLabelStyle}" FontSize="11" Margin="0,0,0,10" />
                                        <ComboBox x:Name="HapticPulseComboBox" Style="{StaticResource SelectInputStyle}" FontSize="12" />
                                    </StackPanel>
                                </Grid>'''
if t.count(old2) != 1:
    raise SystemExit("xaml count=" + str(t.count(old2)))
t = t.replace(old2, new2, 1)
p.write_text(t, encoding="utf-8")
print("patched: XAML 震动强度/震动时间 两个小下拉")
