from pathlib import Path
p = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml")
t = p.read_text(encoding="utf-8")
n1 = t.count('<TextBlock Text="震动强度" Style="{StaticResource InputLabelStyle}" FontSize="11" Margin="0,0,0,12" />')
n2 = t.count('<TextBlock Text="震动时间" Style="{StaticResource InputLabelStyle}" FontSize="11" Margin="0,0,0,12" />')
if n1 != 1 or n2 != 1:
    raise SystemExit(f"counts: strength={n1} time={n2}")
t = t.replace('<TextBlock Text="震动强度" Style="{StaticResource InputLabelStyle}" FontSize="11" Margin="0,0,0,12" />',
              '<TextBlock Text="震动强度" Style="{StaticResource InputLabelStyle}" Margin="0,0,0,12" />', 1)
t = t.replace('<TextBlock Text="震动时间" Style="{StaticResource InputLabelStyle}" FontSize="11" Margin="0,0,0,12" />',
              '<TextBlock Text="震动时间" Style="{StaticResource InputLabelStyle}" Margin="0,0,0,12" />', 1)
p.write_text(t, encoding="utf-8")
print("patched: 移除 FontSize=11，与震动反馈标签字号统一")
