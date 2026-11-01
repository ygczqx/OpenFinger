from pathlib import Path
p = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml")
t = p.read_text(encoding="utf-8")
# 把震动强度 / 震动时间 的标签下边距与震动反馈对齐（10 -> 12）
n1 = t.count('<TextBlock Text="震动强度" Style="{StaticResource InputLabelStyle}" FontSize="11" Margin="0,0,0,10" />')
n2 = t.count('<TextBlock Text="震动时间" Style="{StaticResource InputLabelStyle}" FontSize="11" Margin="0,0,0,10" />')
if n1 != 1 or n2 != 1:
    raise SystemExit(f"counts: strength={n1} time={n2}")
t = t.replace('<TextBlock Text="震动强度" Style="{StaticResource InputLabelStyle}" FontSize="11" Margin="0,0,0,10" />',
              '<TextBlock Text="震动强度" Style="{StaticResource InputLabelStyle}" FontSize="11" Margin="0,0,0,12" />', 1)
t = t.replace('<TextBlock Text="震动时间" Style="{StaticResource InputLabelStyle}" FontSize="11" Margin="0,0,0,10" />',
              '<TextBlock Text="震动时间" Style="{StaticResource InputLabelStyle}" FontSize="11" Margin="0,0,0,12" />', 1)
p.write_text(t, encoding="utf-8")
print("patched: 强度和时间的标签下边距 10 -> 12，与震动反馈对齐")
