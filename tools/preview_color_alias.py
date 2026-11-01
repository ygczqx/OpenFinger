from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/PreviewPage.xaml.cs")
t = p.read_text(encoding="utf-8")
if "using Color =" not in t:
    t = t.replace("using System.Windows.Media.Media3D;",
                  "using System.Windows.Media.Media3D;\nusing Color = System.Windows.Media.Color;", 1)
    p.write_text(t, encoding="utf-8")
    print("patched: alias Color")
