from pathlib import Path
p = Path("src/OpenFinger.Control/Core/HandModel3D.cs")
t = p.read_text(encoding="utf-8")
old = '''            var local = _nodes.TryGetValue(name, out var node) ? node.Local : Matrix4x4.Identity;
            if (rotations.TryGetValue(name, out var extra))
            {
                local = local * extra;
            }
'''
new = '''            var local = _nodes.TryGetValue(name, out var node) ? node.Local : Matrix4x4.Identity;
            if (rotations.TryGetValue(name, out var extra))
            {
                // 行向量约定：v · extra · local —— 旋转作用在父空间、绕关节原点，
                // 不能写成 local * extra，否则会被骨骼自身的非单位缩放拉变形。
                local = extra * local;
            }
'''
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: rotation applied in parent space")
