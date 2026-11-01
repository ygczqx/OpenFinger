from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.xaml.cs")
t = p.read_text(encoding="utf-8")
old = '        CalibrationTabButton.Style = (Style)FindResource("NavButtonStyle");\n        GestureTabButton.Style = (Style)FindResource("NavButtonStyle");\n'
new = '        CalibrationTabButton.Style = (Style)FindResource("NavButtonStyle");\n        PreviewTabButton.Style = (Style)FindResource("NavButtonStyle");\n        GestureTabButton.Style = (Style)FindResource("NavButtonStyle");\n'
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: ActivateButton 重置 PreviewTabButton")
print("导航按钮总数:", t.count('(Style)FindResource("NavButtonStyle")'))
