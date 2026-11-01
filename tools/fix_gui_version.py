from pathlib import Path
p = Path("src/OpenFinger.Control/Generated/OpenFingerVersion.g.cs")
t = p.read_text(encoding="utf-8")
before = t
t = t.replace('Version = "0.2.0"', 'Version = "0.3.0"')
t = t.replace('OpenFinger 0.2.0 / Protocol v2', 'OpenFinger 0.3.0 / Protocol v2')
if t == before:
    raise SystemExit("no change applied")
p.write_text(t, encoding="utf-8")
print("patched: OpenFingerVersion.g.cs -> 0.3.0")
