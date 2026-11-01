from pathlib import Path
p = Path("src/OpenFinger.Control/Core/HandModel3D.cs")
t = p.read_text(encoding="utf-8")
old = "                rotations[name] = Matrix4x4.CreateRotationX(angle);"
new = "                // 手指蜷曲应绕局部 Z 轴（X 轴是手掌法线，绕它转会左右摆）。\n                rotations[name] = Matrix4x4.CreateRotationZ(angle);"
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: rotation axis X -> Z")
