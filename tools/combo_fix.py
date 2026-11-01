from pathlib import Path
p = Path("src/OpenFinger.Control/Styles/Theme.xaml")
t = p.read_text(encoding="utf-8")

item = """    <Style x:Key="ComboInputItemStyle" TargetType="ComboBoxItem">
        <Setter Property="Background" Value="{DynamicResource BrushInput}" />
        <Setter Property="Foreground" Value="{DynamicResource BrushText}" />
        <Setter Property="Padding" Value="12,6" />
    </Style>

"""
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

"""
comment = "    <!-- 可编辑下拉框：与 TextInputStyle 保持同一套主题配色。 -->\n"

# 删掉所有已存在的这两个样式（含重复项）与注释
import re
for _ in range(6):
    before = t
    t = t.replace(item, "").replace(combo, "").replace(comment, "")
    if t == before:
        break

anchor = '    <Style x:Key="TextInputStyle" TargetType="TextBox">\n'
if t.count(anchor) != 1:
    raise SystemExit(f"anchor count={t.count(anchor)}")
t = t.replace(anchor, comment + item + combo + anchor, 1)
p.write_text(t, encoding="utf-8")

# 自检：每个 key 只应出现一次
for key in ("ComboInputStyle", "ComboInputItemStyle"):
    n = t.count('x:Key="%s"' % key)
    print("%s 定义次数 = %d" % (key, n))
    assert n == 1, key
print("theme styles rewritten cleanly")
