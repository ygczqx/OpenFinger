from pathlib import Path

# 1) XAML: 放一个带自定义 MenuItem 模板的 ContextMenu（只作用于这个菜单，不影响其它菜单）
p = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml")
t = p.read_text(encoding="utf-8")
anchor = '''                                <Button x:Name="WifiHistoryButton"'''
menu_res = '''                            <Grid.Resources>
                                <!-- 仅用于"历史"菜单：默认 MenuItem 模板左边会留一块白色图标栏，
                                     这里用最简单的模板覆盖掉，整行都是主题深色。 -->
                                <ContextMenu x:Name="WifiHistoryMenu" x:Shared="False">
                                    <ContextMenu.Resources>
                                        <Style TargetType="MenuItem">
                                            <Setter Property="Foreground" Value="{DynamicResource BrushText}" />
                                            <Setter Property="Template">
                                                <Setter.Value>
                                                    <ControlTemplate TargetType="MenuItem">
                                                        <Border x:Name="Bd"
                                                                Background="Transparent"
                                                                Padding="12,8"
                                                                CornerRadius="4">
                                                            <ContentPresenter ContentSource="Header" VerticalAlignment="Center" />
                                                        </Border>
                                                        <ControlTemplate.Triggers>
                                                            <Trigger Property="IsHighlighted" Value="True">
                                                                <Setter TargetName="Bd" Property="Background" Value="{DynamicResource BrushInput}" />
                                                            </Trigger>
                                                            <Trigger Property="IsEnabled" Value="False">
                                                                <Setter Property="Foreground" Value="{DynamicResource BrushSubText}" />
                                                            </Trigger>
                                                        </ControlTemplate.Triggers>
                                                    </ControlTemplate>
                                                </Setter.Value>
                                            </Setter>
                                        </Style>
                                    </ContextMenu.Resources>
                                </ContextMenu>
                            </Grid.Resources>

'''
idx = t.find(anchor)
if idx < 0:
    raise SystemExit("button anchor not found")
# 把 ContextMenu 放进那个 Grid 的 Resources（Grid 开始标签就在前面）
grid_start = t.rfind("<Grid Margin=\"0,0,0,14\">", 0, idx)
if grid_start < 0:
    raise SystemExit("grid start not found")
insert_at = grid_start + len("<Grid Margin=\"0,0,0,14\">") + 1
t = t[:insert_at] + menu_res + t[insert_at:]
p.write_text(t, encoding="utf-8")
print("patched: DevicesPage.xaml (WifiHistoryMenu)")

# 2) 代码里改用这个菜单
c = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml.cs")
t = c.read_text(encoding="utf-8")
old_call = "        var menu = new System.Windows.Controls.ContextMenu();\n"
if t.count(old_call) != 1:
    raise SystemExit("menu ctor count=" + str(t.count(old_call)))
t = t.replace(old_call, "        var menu = WifiHistoryMenu;\n        menu.Items.Clear();\n", 1)
t = t.replace("this.FindResource", "this.FindResource")  # no-op keeps structure
p.write
c.write_text(t, encoding="utf-8")
print("patched: DevicesPage.xaml.cs (use WifiHistoryMenu)")
