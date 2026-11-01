from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/PreviewPage.xaml.cs")
t = p.read_text(encoding="utf-8")
t = t.replace("new SolidColorBrush(Color.FromRgb(", "new SolidColorBrush(System.Windows.Media.Color.FromRgb(")
p.write_text(t, encoding="utf-8")
print("patched: qualify Color")
