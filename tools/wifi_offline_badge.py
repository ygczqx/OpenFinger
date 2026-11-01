from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml")
t = p.read_text(encoding="utf-8")
old = '''                                            <DataTrigger Binding="{Binding Online}" Value="True">
'''
new = '''                                            <!-- 仅当状态文字正好是"Wi-Fi 离线"时用黄色；其它"离线"保持原样。 -->
                                            <DataTrigger Binding="{Binding Status}" Value="Wi-Fi 离线">
                                                <Setter TargetName="StatusBadge" Property="Background" Value="{DynamicResource BrushWarningBg}" />
                                                <Setter TargetName="StatusBadge" Property="BorderBrush" Value="{DynamicResource BrushWarningBorder}" />
                                                <Setter TargetName="StatusBadgeText" Property="Foreground" Value="{DynamicResource BrushWarningText}" />
                                            </DataTrigger>
                                            <DataTrigger Binding="{Binding Online}" Value="True">
'''
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: only 'Wi-Fi 离线' badge turns yellow")
