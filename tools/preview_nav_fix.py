from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.xaml.cs")
t = p.read_text(encoding="utf-8")
old = "        CalibrationPageView.Visibility = Visibility.Collapsed;\n        GesturePageView.Visibility = Visibility.Collapsed;\n"
new = "        CalibrationPageView.Visibility = Visibility.Collapsed;\n        PreviewPageView.Visibility = Visibility.Collapsed;\n        GesturePageView.Visibility = Visibility.Collapsed;\n"
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: ShowPage collapses PreviewPageView")
