from pathlib import Path
p = Path("src/OpenFinger.Control/Core/HandModel3D.cs")
t = p.read_text(encoding="utf-8")

# 1) 新字段：静止姿势下的 (World*Offset) 的逆
t = t.replace("    private readonly string?[] _fingerBones = new string?[15];\n",
"""    private readonly string?[] _fingerBones = new string?[15];
    // 静止姿势下 World*Offset 并不等于单位矩阵（Blender 导出的绑定/单位偏差），
    // 这里预存它的逆，蒙皮时右乘抵消掉，保证静止时顶点不动。
    private readonly Dictionary<string, Matrix4x4> _restInverse = new(StringComparer.Ordinal);
""", 1)

# 2) 加载后计算 _restInverse
old = """            // 映射\"手指 + 节\" → 骨骼名（大小写不敏感）"""
new = """            // 计算静止姿势下的基准矩阵（此时所有关节角度为 0）
            foreach (var boneName in model._offset.Keys)
            {
                var rest = model.WorldAtRest(boneName) * model._offset[boneName];
                if (Matrix4x4.Invert(rest, out var inverse))
                {
                    model._restInverse[boneName] = inverse;
                }
            }

            // 映射\"手指 + 节\" → 骨骼名（大小写不敏感）"""
if t.count(old) != 1:
    raise SystemExit("rest anchor count=" + str(t.count(old)))
t = t.replace(old, new, 1)

# 3) 静止世界矩阵的辅助方法（不叠加额外旋转）
anchor = "    /// <summary>\n    /// 按五指的弯曲度"
rest_method = '''    private Matrix4x4 WorldAtRest(string name)
    {
        var local = _nodes.TryGetValue(name, out var node) ? node.Local : Matrix4x4.Identity;
        var parent = _nodes.TryGetValue(name, out var info) ? info.Parent : null;
        return parent is null ? local : WorldAtRest(parent) * local;
    }

'''
if t.count(anchor) != 1:
    raise SystemExit("anchor count=" + str(t.count(anchor)))
t = t.replace(anchor, rest_method + anchor, 1)

# 4) 蒙皮矩阵右乘静止逆
old4 = "            skin[name] = WorldOf(name) * _offset[name];"
new4 = """            var raw = WorldOf(name) * _offset[name];
            skin[name] = _restInverse.TryGetValue(name, out var restInv) ? raw * restInv : raw;"""
if t.count(old4) != 1:
    raise SystemExit("skin count=" + str(t.count(old4)))
t = t.replace(old4, new4, 1)

p.write_text(t, encoding="utf-8")
print("patched: rest-pose normalization")
