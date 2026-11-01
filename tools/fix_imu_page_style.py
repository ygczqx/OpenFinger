from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/ImuPage.xaml")
t = p.read_text(encoding="utf-8")
old = '<TextBlock Grid.Row="0" Grid.Column="0" Text="位置" style="{x:Null}" Foreground="{DynamicResource BrushSubText}" FontSize="12" Margin="0,0,0,8" />'
new = '<TextBlock Grid.Row="0" Grid.Column="0" Text="位置" Foreground="{DynamicResource BrushSubText}" FontSize="12" Margin="0,0,0,8" />'
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: 去掉错误的 style 属性")
