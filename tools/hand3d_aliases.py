from pathlib import Path
p = Path("src/OpenFinger.Control/Core/HandModel3D.cs")
t = p.read_text(encoding="utf-8")
old_head = '''using System.Numerics;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Assimp;

namespace OpenFinger.Control.Core;'''
new_head = '''using System.IO;
using Assimp;
using AssimpContext = Assimp.AssimpContext;
using MeshGeometry3D = System.Windows.Media.Media3D.MeshGeometry3D;
using GeometryModel3D = System.Windows.Media.Media3D.GeometryModel3D;
using Material = System.Windows.Media.Media3D.Material;
using Point3D = System.Windows.Media.Media3D.Point3D;
using Point3DCollection = System.Windows.Media.Media3D.Point3DCollection;
using Int32Collection = System.Windows.Media.Int32Collection;
using Matrix4x4 = System.Numerics.Matrix4x4;
using Vector3 = System.Numerics.Vector3;

namespace OpenFinger.Control.Core;'''
if t.count(old_head) != 1:
    raise SystemExit("head count=" + str(t.count(old_head)))
t = t.replace(old_head, new_head, 1)

# 转换函数参数改为 Assimp 的矩阵类型
t = t.replace("    private static Matrix4x4 ToNumerics(Matrix4x4 assimp)",
              "    private static Matrix4x4 ToNumerics(Assimp.Matrix4x4 assimp)", 1)
# PostProcessSteps 是 Assimp 的，无需改
p.write_text(t, encoding="utf-8")
print("patched: type aliases")
