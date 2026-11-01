from pathlib import Path

p = Path(__file__).resolve().parents[1] / "src" / "OpenFinger.Control" / "Pages" / "DevicesPage.xaml"
t = p.read_text(encoding="utf-8")

old = '''                            <ComboBox x:Name="WifiSsidComboBox"
                                      IsEditable="True"
                                      Style="{StaticResource ComboInputStyle}"
                                      Text="{Binding Ssid, UpdateSourceTrigger=PropertyChanged}"
                                      SelectionChanged="OnWifiHistorySelected"
                                      DropDownOpened="OnWifiHistoryDropDownOpened"
                                      Margin="0,0,0,14" />
'''
new = '''                            <ComboBox x:Name="WifiSsidComboBox"
                                      IsEditable="True"
                                      Style="{StaticResource ComboInputStyle}"
                                      Text="{Binding Ssid, UpdateSourceTrigger=PropertyChanged}"
                                      SelectionChanged="OnWifiHistorySelected"
                                      DropDownOpened="OnWifiHistoryDropDownOpened"
                                      Margin="0,0,0,14">
                                <!-- 可编辑 ComboBox 内部嵌了一个 TextBox（PART_EditableTextBox），
                                     它默认用系统白底，必须在这一层覆盖成主题色。 -->
                                <ComboBox.Resources>
                                    <Style TargetType="TextBox">
                                        <Setter Property="Background" Value="{DynamicResource BrushInput}" />
                                        <Setter Property="Foreground" Value="{DynamicResource BrushText}" />
                                        <Setter Property="BorderThickness" Value="0" />
                                        <Setter Property="Padding" Value="0" />
                                        <Setter Property="VerticalContentAlignment" Value="Center" />
                                    </Style>
                                    <Style TargetType="ToggleButton" BasedOn="{StaticResource ComboToggleStyle}" />
                                </ComboBox.Resources>
                            </ComboBox>
'''
if t.count(old) != 1:
    raise SystemExit(f"anchor count={t.count(old)}")
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: inner TextBox/ToggleButton themed")

# add the ComboToggleStyle to the theme (arrow button keeps the theme colour)
theme = Path(__file__).resolve().parents[1] / "src" / "OpenFinger.Control" / "Styles" / "Theme.xaml"
tt = theme.read_text(encoding="utf-8")
if 'x:Key="ComboToggleStyle"' not in tt:
    anchor = '    <Style x:Key="ComboInputItemStyle" TargetType="ComboBoxItem">\n'
    if tt.count(anchor) != 1:
        raise SystemExit(f"theme anchor count={tt.count(anchor)}")
    toggle = '''    <!-- 可编辑下拉框右侧的箭头按钮：去掉默认灰底，跟随主题。 -->
    <Style x:Key="ComboToggleStyle" TargetType="ToggleButton">
        <Setter Property="Background" Value="Transparent" />
        <Setter Property="Foreground" Value="{DynamicResource BrushSubText}" />
        <Setter Property="BorderThickness" Value="0" />
        <Setter Property="Template">
            <Setter.Value>
                <ControlTemplate TargetType="ToggleButton">
                    <Border Background="Transparent" Padding="4,0">
                        <TextBlock Text="▾"
                                   FontSize="12"
                                   Foreground="{TemplateBinding Foreground}"
                                   HorizontalAlignment="Center"
                                   VerticalAlignment="Center" />
                    </Border>
                </ControlTemplate>
            </Setter.Value>
        </Setter>
    </Style>

'''
    tt = tt.replace(anchor, toggle + anchor, 1)
    theme.write_text(tt, encoding="utf-8")
    print("patched: Theme.xaml (ComboToggleStyle)")
