from pathlib import Path
p = Path("src/OpenFinger.Control/Controls/FingerCard.xaml")
t = p.read_text(encoding="utf-8")
old = '''                <StackPanel Orientation="Horizontal">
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
new = old.replace('FontSize="13"', 'FontSize="16"')
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: inline finger label/value 13 -> 16")
