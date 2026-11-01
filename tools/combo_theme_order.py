from pathlib import Path
p = Path("src/OpenFinger.Control/Styles/Theme.xaml")
t = p.read_text(encoding="utf-8")
combo = """    <Style x:Key="ComboInputStyle" TargetType="ComboBox">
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

"""
item = """    <Style x:Key="ComboInputItemStyle" TargetType="ComboBoxItem">
        <Setter Property="Background" Value="{DynamicResource BrushInput}" />
        <Setter Property="Foreground" Value="{DynamicResource BrushText}" />
        <Setter Property="Padding" Value="12,6" />
    </Style>

"""
if combo not in t:
    raise SystemExit("combo block not found")
reordered = item + combo.replace(' ItemContainerStyle' + '="{StaticResource ComboInputItemStyle}"', ' ItemContainerStyle="{StaticResource ComboInputItemStyle}"')
t = t.replace(combo, reordered, 1)
p.write_text(t, encoding="utf-8")
print("reordered: ComboInputItemStyle now precedes ComboInputStyle")
