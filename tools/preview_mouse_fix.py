from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/PreviewPage.xaml.cs")
t = p.read_text(encoding="utf-8")
t = t.replace("OnViewportMouseMove(object sender, MouseEventArgs e)", "OnViewportMouseMove(object sender, System.Windows.Input.MouseEventArgs e)")
p.write_text(t, encoding="utf-8")
print("patched: qualify MouseEventArgs")
