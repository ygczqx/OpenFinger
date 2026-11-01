from pathlib import Path
p = Path("src/OpenFinger.Control/Controls/FingerCard.xaml")
t = p.read_text(encoding="utf-8")

# 1) 缩小卡片内边距
old_border = '<Border Style="{StaticResource CardBorderStyle}">'
new_border = '<Border Style="{StaticResource CardBorderStyle}" Padding="16,12">'
if t.count(old_border) != 1:
    raise SystemExit("border count=" + str(t.count(old_border)))
t = t.replace(old_border, new_border, 1)

# 2) 第一行：名称 + "：" + 百分比，放在同一行
old_row0 = '''            <DockPanel Grid.Row="0" Margin="0,0,0,10">
                <TextBlock Text="{Binding FingerName, RelativeSource={RelativeSource AncestorType=UserControl}}"
                           FontSize="13"
                           FontWeight="Medium"
                           Foreground="{DynamicResource BrushSubText}" />
'''
new_row0 = '''            <DockPanel Grid.Row="0" Margin="0,0,0,8">
                <StackPanel Orientation="Horizontal">
                    <TextBlock Text="{Binding FingerName, RelativeSource={RelativeSource AncestorType=UserControl}}"
                               FontSize="13"
                               FontWeight="Medium"
                               VerticalAlignment="Center"
                               Foreground="{DynamicResource BrushSubText}" />
                    <TextBlock Text="："
                               FontSize="13"
                               FontWeight="Medium"
                               VerticalAlignment="Center"
                               Foreground="{DynamicResource BrushSubText}" />
                    <TextBlock x:Name="SimpleTextVal"
                               Text="{Binding DisplayValue, RelativeSource={RelativeSource AncestorType=UserControl}}"
                               FontSize="13"
                               FontWeight="Bold"
                               VerticalAlignment="Center"
                               Foreground="{DynamicResource BrushText}" />
                </StackPanel>
'''
if t.count(old_row0) != 1:
    raise SystemExit("row0 count=" + str(t.count(old_row0)))
t = t.replace(old_row0, new_row0, 1)

# 3) 删除原来单独那一行百分比（已并入第一行）
old_row2 = '''            <TextBlock Grid.Row="2"
                       x:Name="SimpleTextVal"
                       Text="{Binding DisplayValue, RelativeSource={RelativeSource AncestorType=UserControl}}"
                       FontSize="16"
                       FontWeight="Bold"
                       Foreground="{DynamicResource BrushText}" />

'''
if t.count(old_row2) != 1:
    raise SystemExit("row2 count=" + str(t.count(old_row2)))
t = t.replace(old_row2, "", 1)

# 4) 进度条下边距缩小
t = t.replace('''                          Value="{Binding Value, RelativeSource={RelativeSource AncestorType=UserControl}}"
                          Margin="0,0,0,10"''',
'''                          Value="{Binding Value, RelativeSource={RelativeSource AncestorType=UserControl}}"
                          Margin="0,0,0,6"''', 1)

p.write_text(t, encoding="utf-8")
print("patched: name:value inline + tighter spacing")
print("SimpleTextVal 出现次数:", t.count('x:Name="SimpleTextVal"'))
