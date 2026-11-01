from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml")
t = p.read_text(encoding="utf-8")
old = '''                                            <DataTrigger Binding="{Binding Online}" Value="True">
'''
new = '''                                            <!-- 离线：徽章用黄色（警告），而不是沿用默认灰或误用绿色。 -->
                                            <DataTrigger Binding="{Binding Online}" Value="False">
                                                <Setter TargetName="StatusBadge" Property="Background" Value="{DynamicResource BrushWarningBg}" />
                                                <Setter TargetName="StatusBadge" Property="BorderBrush" Value="{DynamicResource BrushWarningBorder}" />
                                                <Setter TargetName="StatusBadgeText" Property="Foreground" Value="{DynamicResource BrushWarningText}" />
                                            </DataTrigger>
                                            <DataTrigger Binding="{Binding Online}" Value="True">
'''
if t.count(old) != 1:
    raise SystemExit("trigger anchor count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: offline badge -> warning colors")
