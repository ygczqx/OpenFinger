from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/ImuPage.xaml.cs")
t = p.read_text(encoding="utf-8")
if "using System.Windows.Media.Media3D;" not in t:
    t = t.replace("using System.Windows.Media;",
                  "using System.Windows.Media;\nusing System.Windows.Media.Media3D;\nusing Quaternion = System.Windows.Media.Media3D.Quaternion;", 1)
    p.write_text(t, encoding="utf-8")
    print("patched: 补 Media3D using（Quaternion）")
