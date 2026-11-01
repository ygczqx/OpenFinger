from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/PreviewPage.xaml.cs")
t = p.read_text(encoding="utf-8")
t = t.replace("fingers[0].Value", "fingers[0].Bend").replace("fingers[1].Value", "fingers[1].Bend")
t = t.replace("fingers[2].Value", "fingers[2].Bend").replace("fingers[3].Value", "fingers[3].Bend")
t = t.replace("fingers[4].Value", "fingers[4].Bend")
p.write_text(t, encoding="utf-8")
print("patched: Bend property")
