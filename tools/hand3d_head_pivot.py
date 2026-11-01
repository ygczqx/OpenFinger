from pathlib import Path
p = Path("src/OpenFinger.Control/Core/HandModel3D.cs")
t = p.read_text(encoding="utf-8")
old = '''            if (rotations.TryGetValue(name, out var extra))
            {
                // 行向量约定：v · extra · local —— 旋转作用在父空间、绕关节原点，
                // 不能写成 local * extra，否则会被骨骼自身的非单位缩放拉变形。
                local = extra * local;
            }
'''
new = '''            if (rotations.TryGetValue(name, out var extra))
            {
                // 行向量约定下，旋转必须绕"骨骼自己的骨头端(head)"，而不是父空间原点；
                // 否则各段会互相挤压，表现为手指塌陷。这里包成 T(-head)·R·T(head)。
                var head = new Vector3(local.M41, local.M42, local.M43);
                var toOrigin = Matrix4x4.CreateTranslation(-head);
                var backToHead = Matrix4x4.CreateTranslation(head);
                local = toOrigin * extra * backToHead * local;
            }
'''
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: rotate around bone head")
