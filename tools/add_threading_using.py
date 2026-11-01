from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/CalibrationPage.xaml.cs")
t = p.read_text(encoding="utf-8")
if "using System.Windows.Threading;" not in t:
    # 插在第一个 using 之后
    idx = t.find("using ")
    if idx < 0:
        t = "using System.Windows.Threading;\n" + t
    else:
        line_end = t.find("\n", idx) + 1
        t = t[:line_end] + "using System.Windows.Threading;\n" + t[line_end:]
    p.write_text(t, encoding="utf-8")
    print("patched: using System.Windows.Threading")
