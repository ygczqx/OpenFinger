from pathlib import Path
p = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml")
t = p.read_text(encoding="utf-8")
old = '''                                <Grid Margin="0,0,0,12">
                                    <Grid.ColumnDefinitions>
                                        <ColumnDefinition Width="2*" />
                                        <ColumnDefinition Width="10" />
                                        <ColumnDefinition Width="*" />
                                        <ColumnDefinition Width="10" />
                                        <ColumnDefinition Width="*" />
                                    </Grid.ColumnDefinitions>'''
new = '''                                <Grid Margin="0,0,0,12">
                                    <Grid.ColumnDefinitions>
                                        <ColumnDefinition Width="*" />
                                        <ColumnDefinition Width="10" />
                                        <ColumnDefinition Width="88" />
                                        <ColumnDefinition Width="10" />
                                        <ColumnDefinition Width="88" />
                                    </Grid.ColumnDefinitions>'''
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: 震动反馈 GPIO 恢复占满剩余宽度，强度/时间固定 88px")
