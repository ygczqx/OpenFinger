from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/PreviewPage.xaml.cs")
t = p.read_text(encoding="utf-8")
t = t.replace("OpenFinger.Control.Core.MainVm", "OpenFinger.Control.MainVm")
p.write_text(t, encoding="utf-8")
print("patched namespace -> OpenFinger.Control")
