from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml")
t = p.read_text(encoding="utf-8")
block = '''                                            <!-- 离线：徽章用黄色（警告），而不是沿用默认灰或误用绿色。 -->
                                            <DataTrigger Binding="{Binding Online}" Value="False">
                                                <Setter TargetName="StatusBadge" Property="Background" Value="{DynamicResource BrushWarningBg}" />
                                                <Setter TargetName="StatusBadge" Property="BorderBrush" Value="{DynamicResource BrushWarningBorder}" />
                                                <Setter TargetName="StatusBadgeText" Property="Foreground" Value="{DynamicResource BrushWarningText}" />
                                            </DataTrigger>
'''
if t.count(block) != 1:
    raise SystemExit("block count=" + str(t.count(block)))
t = t.replace(block, "", 1)
p.write_text(t, encoding="utf-8")
print("reverted: offline badge yellow trigger removed")
print("remaining triggers:", t.count('<DataTrigger Binding="{Binding Online}"'))
