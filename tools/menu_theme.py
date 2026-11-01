from pathlib import Path

# 1) 历史按钮套主题按钮样式
p = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml")
t = p.read_text(encoding="utf-8")
old = '''                                <Button x:Name="WifiHistoryButton"
                                        Grid.Column="2"
                                        Content="历史 ▾"
                                        Height="36"
                                        MinWidth="72"
                                        Padding="10,0"
                                        Click="OnWifiHistoryButtonClick" />'''
new = '''                                <Button x:Name="WifiHistoryButton"
                                        Grid.Column="2"
                                        Content="历史 ▾"
                                        Style="{StaticResource SecondaryButtonStyle}"
                                        Height="36"
                                        MinWidth="72"
                                        Padding="10,0"
                                        Click="OnWifiHistoryButtonClick" />'''
if t.count(old) != 1:
    raise SystemExit("button anchor count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: history button uses SecondaryButtonStyle")

# 2) 主题里补 ContextMenu / MenuItem 的深色样式（隐式样式，全局生效）
theme = Path("src/OpenFinger.Control/Styles/Theme.xaml")
tt = theme.read_text(encoding="utf-8")
if 'TargetType="ContextMenu"' not in tt:
    anchor = '    <Style x:Key="ComboInputItemStyle" TargetType="ComboBoxItem">\n'
    if tt.count(anchor) != 1:
        raise SystemExit("theme anchor count=" + str(tt.count(anchor)))
    menu_styles = '''    <!-- 右键/下拉菜单：跟随主题深色，避免默认白底。 -->
    <Style TargetType="ContextMenu">
        <Setter Property="Background" Value="{DynamicResource BrushPanel}" />
        <Setter Property="BorderBrush" Value="{DynamicResource BrushBorder}" />
        <Setter Property="BorderThickness" Value="1" />
        <Setter Property="Padding" Value="4" />
        <Setter Property="HasDropShadow" Value="False" />
        <Setter Property="Foreground" Value="{DynamicResource BrushText}" />
    </Style>

    <Style TargetType="MenuItem">
        <Setter Property="Background" Value="Transparent" />
        <Setter Property="Foreground" Value="{DynamicResource BrushText}" />
        <Setter Property="Padding" Value="12,8" />
        <Setter Property="FontSize" Value="13" />
    </Style>

'''
    tt = tt.replace(anchor, menu_styles + anchor, 1)
    theme.write_text(tt, encoding="utf-8")
    print("patched: Theme.xaml (ContextMenu + MenuItem)")
