from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/PreviewPage.xaml.cs")
t = p.read_text(encoding="utf-8")
n1 = t.count("new ScaleTransform3D(6.5, 6.5, 6.5)")
t = t.replace("new ScaleTransform3D(6.5, 6.5, 6.5)", "new ScaleTransform3D(9.5, 9.5, 9.5)")
n2 = t.count("private double _camDistance = 7.2;")
t = t.replace("private double _camDistance = 7.2;", "private double _camDistance = 15.0;")
p.write_text(t, encoding="utf-8")
print("scale restored:", n1, " camera distance set:", n2)
