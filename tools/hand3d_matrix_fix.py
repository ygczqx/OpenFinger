from pathlib import Path
p = Path("src/OpenFinger.Control/Core/HandModel3D.cs")
t = p.read_text(encoding="utf-8")

# 1) 转置转换：Assimp 是列向量约定，System.Numerics 是行向量约定
old = '''    private static Matrix4x4 ToNumerics(Assimp.Matrix4x4 assimp)
    {
        // Assimp 的 Matrix4x4 与 System.Numerics.Matrix4x4 字段顺序一致
        return new Matrix4x4(
            assimp.A1, assimp.A2, assimp.A3, assimp.A4,
            assimp.B1, assimp.B2, assimp.B3, assimp.B4,
            assimp.C1, assimp.C2, assimp.C3, assimp.C4,
            assimp.D1, assimp.D2, assimp.D3, assimp.D4);
    }'''
new = '''    private static Matrix4x4 ToNumerics(Assimp.Matrix4x4 assimp)
    {
        // Assimp 用列向量约定（v' = M·v），System.Numerics 用行向量约定（v' = v·M），
        // 所以这里必须做转置，否则静止姿势就会被错误缩放/平移。
        return new Matrix4x4(
            assimp.A1, assimp.B1, assimp.C1, assimp.D1,
            assimp.A2, assimp.B2, assimp.C2, assimp.D2,
            assimp.A3, assimp.B3, assimp.C3, assimp.D3,
            assimp.A4, assimp.B4, assimp.C4, assimp.D4);
    }'''
if t.count(old) != 1:
    raise SystemExit("tonumerics count=" + str(t.count(old)))
t = t.replace(old, new, 1)

# 2) 世界矩阵累乘顺序：行向量下应 parent * local
old2 = '''            var local = _nodes.TryGetValue(name, out var node) ? node.Local : Matrix4x4.Identity;
            if (rotations.TryGetValue(name, out var extra))
            {
                local *= extra;
            }

            var parent = _nodes.TryGetValue(name, out var info) ? info.Parent : null;
            var result = parent is null ? local : local * WorldOf(parent);'''
new2 = '''            var local = _nodes.TryGetValue(name, out var node) ? node.Local : Matrix4x4.Identity;
            if (rotations.TryGetValue(name, out var extra))
            {
                local = local * extra;
            }

            var parent = _nodes.TryGetValue(name, out var info) ? info.Parent : null;
            var result = parent is null ? local : WorldOf(parent) * local;'''
if t.count(old2) != 1:
    raise SystemExit("world count=" + str(t.count(old2)))
t = t.replace(old2, new2, 1)

# 3) skin 矩阵：行向量下是 World * Offset
old3 = "            skin[name] = _offset[name] * WorldOf(name);"
new3 = "            skin[name] = WorldOf(name) * _offset[name];"
if t.count(old3) != 1:
    raise SystemExit("skin count=" + str(t.count(old3)))
t = t.replace(old3, new3, 1)

p.write_text(t, encoding="utf-8")
print("patched: matrix conventions (transpose + row order)")
