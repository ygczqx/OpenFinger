from pathlib import Path
p = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml")
t = p.read_text(encoding="utf-8")
old = '''                                        <ComboBox x:Name="ButtonSystemComboBox" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,12" />
                                        <TextBlock Text="A 按键（左手 X）" Style="{StaticResource InputLabelStyle}" />
                                        <ComboBox x:Name="ButtonAComboBox" Style="{StaticResource SelectInputStyle}" />
'''
new = '''                                        <ComboBox x:Name="ButtonAComboBox" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,12" />
                                        <TextBlock Text="系统按键" Style="{StaticResource InputLabelStyle}" />
                                        <ComboBox x:Name="ButtonSystemComboBox" Style="{StaticResource SelectInputStyle}" />
'''
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
t = t.replace(old, new, 1)
# 标签："系统按键" 原来在第一行，现在移到第二行 —— 需要把第一行标签改成 A 按键
old2 = '''                                        <TextBlock Text="系统按键" Style="{StaticResource InputLabelStyle}" />
                                        <ComboBox x:Name="ButtonAComboBox" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,12" />
                                        <TextBlock Text="系统按键" Style="{StaticResource InputLabelStyle}" />
                                        <ComboBox x:Name="ButtonSystemComboBox" Style="{StaticResource SelectInputStyle}" />
'''
new2 = '''                                        <TextBlock Text="A 按键（左手 X）" Style="{StaticResource InputLabelStyle}" />
                                        <ComboBox x:Name="ButtonAComboBox" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,12" />
                                        <TextBlock Text="系统按键" Style="{StaticResource InputLabelStyle}" />
                                        <ComboBox x:Name="ButtonSystemComboBox" Style="{StaticResource SelectInputStyle}" />
'''
if t.count(old2) != 1:
    raise SystemExit("label anchor count=" + str(t.count(old2)))
t = t.replace(old2, new2, 1)
p.write_text(t, encoding="utf-8")
print("patched: 系统按键 与 A 按键 互换位置")
