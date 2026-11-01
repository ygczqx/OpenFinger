from pathlib import Path
p = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml")
t = p.read_text(encoding="utf-8")
old = '''                                    <StackPanel Grid.Column="0">
                                        <TextBlock Text="VRX ADC" Style="{StaticResource InputLabelStyle}" />
                                        <ComboBox x:Name="JoystickVrxComboBox" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,12" />
                                        <TextBlock Text="VRY ADC" Style="{StaticResource InputLabelStyle}" />
                                        <ComboBox x:Name="JoystickVryComboBox" Style="{StaticResource SelectInputStyle}" />
                                    </StackPanel>

                                    <StackPanel Grid.Column="2">
                                        <TextBlock Text="SW GPIO" Style="{StaticResource InputLabelStyle}" />
                                        <ComboBox x:Name="JoystickSwComboBox" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,8" />
'''
new = '''                                    <StackPanel Grid.Column="0">
                                        <TextBlock Text="VRX ADC" Style="{StaticResource InputLabelStyle}" />
                                        <ComboBox x:Name="JoystickVrxComboBox" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,12" />
                                        <TextBlock Text="SW GPIO" Style="{StaticResource InputLabelStyle}" />
                                        <ComboBox x:Name="JoystickSwComboBox" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,12" />
                                    </StackPanel>

                                    <StackPanel Grid.Column="2">
                                        <TextBlock Text="VRY ADC" Style="{StaticResource InputLabelStyle}" />
                                        <ComboBox x:Name="JoystickVryComboBox" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,8" />
'''
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: VRX 下方改为 SW GPIO，右列改为 VRY ADC")
