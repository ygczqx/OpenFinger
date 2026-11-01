from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/PreviewPage.xaml.cs")
t = p.read_text(encoding="utf-8")
before = t.count("new ScaleTransform3D(9.5, 9.5, 9.5)")
t = t.replace("new ScaleTransform3D(9.5, 9.5, 9.5)", "new ScaleTransform3D(6.5, 6.5, 6.5)")
p.write_text(t, encoding="utf-8")
print("scale 9.5 -> 6.5, occurrences:", before)
