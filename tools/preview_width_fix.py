from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/PreviewPage.xaml.cs")
t = p.read_text(encoding="utf-8")
old = "private static readonly double[] FingerWidth = { 0.014, 0.013, 0.012 };"
new = "private static readonly double[] FingerWidth = { 0.0145, 0.0140, 0.0132, 0.0124, 0.0112 };   // 拇指..小指"
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: FingerWidth 补足 5 个值")
