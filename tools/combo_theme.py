from pathlib import Path

root = Path(__file__).resolve().parents[1] / "src" / "OpenFinger.Control"

# 1) theme: add ComboBox styles next to TextInputStyle
theme = root / "Styles" / "Theme.xaml"
t = theme.read_text(encoding="utf-8")
anchor = '    <Style x:Key="TextInputStyle" TargetType="TextBox">\n'
if t.count(anchor) != 1:
    raise SystemExit(f"theme anchor count={t.count(anchor)}")

combo_styles = '''    <!-- 可编辑下拉框：与 TextInputStyle 保持同一套主题配色。 -->
    <Style x:Key="ComboInputStyle" TargetType="ComboBox">
        <Setter Property="Height" Value="36" />
        <Setter Property="Padding" Value="12,0" />
        <Setter Property="VerticalContentAlignment" Value="Center" />
        <Setter Property="Background" Value="{DynamicResource BrushInput}" />
        <Setter Property="BorderBrush" Value="{DynamicResource BrushBorder}" />
        <Setter Property="BorderThickness" Value="1" />
        <Setter Property="Foreground" Value="{DynamicResource BrushText}" />
        <Setter Property="ItemContainerStyle" Value="{StaticResource ComboInputItemStyle}" />
    </Style>

    <Style x:Key="ComboInputItemStyle" TargetType="ComboBoxItem">
        <Setter Property="Background" Value="{DynamicResource BrushInput}" />
        <Setter Property="Foreground" Value="{DynamicResource BrushText}" />
        <Setter Property="Padding" Value="12,6" />
    </Style>

'''
theme.write_text(t.replace(anchor, combo_styles + anchor, 1), encoding="utf-8")
print("patched: Theme.xaml (ComboInputStyle)")

# 2) page: apply the style to the SSID combo
page = root / "Pages" / "DevicesPage.xaml"
t = page.read_text(encoding="utf-8")
old = '''                            <ComboBox x:Name="WifiSsidComboBox"
                                      IsEditable="True"
                                      Text="{Binding Ssid, UpdateSourceTrigger=PropertyChanged}"
'''
new = '''                            <ComboBox x:Name="WifiSsidComboBox"
                                      IsEditable="True"
                                      Style="{StaticResource ComboInputStyle}"
                                      Text="{Binding Ssid, UpdateSourceTrigger=PropertyChanged}"
'''
if t.count(old) != 1:
    raise SystemExit(f"page anchor count={t.count(old)}")
page.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: DevicesPage.xaml (ComboInputStyle applied)")
