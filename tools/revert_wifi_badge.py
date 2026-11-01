from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml")
t = p.read_text(encoding="utf-8")
block = '''                                            <!-- 仅当状态文字正好是"Wi-Fi 离线"时用黄色；其它"离线"保持原样。 -->
                                            <DataTrigger Binding="{Binding Status}" Value="Wi-Fi 离线">
                                                <Setter TargetName="StatusBadge" Property="Background" Value="{DynamicResource BrushWarningBg}" />
                                                <Setter TargetName="StatusBadge" Property="BorderBrush" Value="{DynamicResource BrushWarningBorder}" />
                                                <Setter TargetName="StatusBadgeText" Property="Foreground" Value="{DynamicResource BrushWarningText}" />
                                            </DataTrigger>
'''
if t.count(block) != 1:
    raise SystemExit("block count=" + str(t.count(block)))
t = t.replace(block, "", 1)
p.write_text(t, encoding="utf-8")
print("reverted: Status=Wi-Fi 离线 trigger removed")
print("DataTrigger Online 条数:", t.count('Binding="{Binding Online}"'))
print("DataTrigger Status 条数:", t.count('Binding="{Binding Status}"'))
