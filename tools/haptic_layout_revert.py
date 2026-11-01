from pathlib import Path
p = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml")
t = p.read_text(encoding="utf-8")
old = '''                                    <Grid.ColumnDefinitions>
                                        <ColumnDefinition Width="*" />
                                        <ColumnDefinition Width="10" />
                                        <ColumnDefinition Width="88" />
                                        <ColumnDefinition Width="10" />
                                        <ColumnDefinition Width="88" />
                                    </Grid.ColumnDefinitions>'''
new = '''                                    <Grid.ColumnDefinitions>
                                        <ColumnDefinition Width="2*" />
                                        <ColumnDefinition Width="10" />
                                        <ColumnDefinition Width="*" />
                                        <ColumnDefinition Width="10" />
                                        <ColumnDefinition Width="*" />
                                    </Grid.ColumnDefinitions>'''
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("reverted: 恢复 2:1:1 布局（震动反馈最宽、强度/时间各占 1 份）")
