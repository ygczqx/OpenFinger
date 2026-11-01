from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/ImuPage.xaml.cs")
t = p.read_text(encoding="utf-8")
old = """        if (q.LengthSquared < 1e-9)
        {
            return;
        }"""
new = """        if (w * w + x * x + y * y + z * z < 1e-9)
        {
            return;
        }"""
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: 去掉 LengthSquared")
