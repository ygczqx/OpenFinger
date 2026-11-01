from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/PreviewPage.xaml.cs")
t = p.read_text(encoding="utf-8")
t = t.replace("OpenFinger.Control.Core.MainViewModel", "OpenFinger.Control.Core.MainVm")
p.write_text(t, encoding="utf-8")
print("patched: MainVm")
