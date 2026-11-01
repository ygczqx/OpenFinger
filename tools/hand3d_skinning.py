"""Load the rigged FBX hand with AssimpNet and CPU-skin it in the preview page."""
from pathlib import Path
import shutil

ROOT = Path(__file__).resolve().parents[1]
CTL = ROOT / "src" / "OpenFinger.Control"
ASSETS = CTL / "Assets"
CORE = CTL / "Core"

# 1) 把 FBX 作为资源嵌入
src = ROOT / "src" / "右手.fbx"
dst = ASSETS / "hand.fbx"
if src.exists():
    shutil.copy2(src, dst)
    print("copied: Assets/hand.fbx")

csproj = CTL / "OpenFinger.Control.csproj"
t = csproj.read_text(encoding="utf-8")
if "Assets\\hand.fbx" not in t:
    old = '    <EmbeddedResource Include="Assets\\hand.obj" />'
    new = ('    <EmbeddedResource Include="Assets\\hand.obj" />\n'
           '    <EmbeddedResource Include="Assets\\hand.fbx" />')
    if t.count(old) == 1:
        t = t.replace(old, new, 1)
    else:
        t = t.replace("</Project>", '  <ItemGroup>\n    <EmbeddedResource Include="Assets\\hand.fbx" />\n  </ItemGroup>\n\n</Project>', 1)
    csproj.write_text(t, encoding="utf-8")
    print("patched: csproj EmbeddedResource hand.fbx")

# 2) 蒙皮模型类
(CORE / "HandModel3D.cs").write_text('''using System.Numerics;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Assimp;

namespace OpenFinger.Control.Core;

/// <summary>
/// 读取带骨骼的右手 FBX，并在 CPU 上按手指弯曲角度做线性混合蒙皮（LBS）。
/// 骨骼命名约定（Blender 导出）：Hand.R / Thumb Proximal.R / ... / Little Distal.R。
/// </summary>
public sealed class HandModel3D
{
    private static readonly string[] FingerKeys = { "Thumb", "Index", "Middle", "Ring", "Little" };
    private static readonly string[] SegmentKeys = { "Proximal", "Intermediate", "Distal" };

    // 每节的最大弯曲角（度）
    private static readonly double[] SegmentAngles = { 38, 62, 45 };

    private readonly MeshGeometry3D _mesh;
    private readonly Point3D[] _basePositions;
    private readonly List<(int Vertex, string Bone, float Weight)> _weights = new();
    private readonly Dictionary<string, Matrix4x4> _offset = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string? Parent, Matrix4x4 Local)> _nodes = new(StringComparer.Ordinal);
    private readonly string?[] _fingerBones = new string?[15];

    public GeometryModel3D Model { get; }

    private HandModel3D(MeshGeometry3D mesh, Point3D[] basePositions, Material material)
    {
        _mesh = mesh;
        _basePositions = basePositions;
        Model = new GeometryModel3D(mesh, material);
    }

    public static HandModel3D? TryLoad(Stream stream, Material material)
    {
        try
        {
            using var ctx = new AssimpContext();
            var scene = ctx.ImportFileFromStream(stream, PostProcessSteps.Triangulate | PostProcessSteps.JoinIdenticalVertices);
            if (scene is null || scene.MeshCount == 0)
            {
                return null;
            }

            var mesh = scene.Meshes[0];
            var positions = new Point3DCollection(mesh.VertexCount);
            var basePositions = new Point3D[mesh.VertexCount];
            for (var i = 0; i < mesh.VertexCount; i++)
            {
                var v = mesh.Vertices[i];
                var p = new Point3D(v.X, v.Y, v.Z);
                positions.Add(p);
                basePositions[i] = p;
            }

            var indices = new Int32Collection(mesh.FaceCount * 3);
            foreach (var face in mesh.Faces)
            {
                if (face.IndexCount < 3)
                {
                    continue;
                }

                for (var i = 2; i < face.IndexCount; i++)
                {
                    indices.Add(face.Indices[0]);
                    indices.Add(face.Indices[i - 1]);
                    indices.Add(face.Indices[i]);
                }
            }

            var geo = new MeshGeometry3D
            {
                Positions = positions,
                TriangleIndices = indices,
            };

            var model = new HandModel3D(geo, basePositions, material);

            // 骨骼偏移矩阵 + 顶点权重
            foreach (var bone in mesh.Bones)
            {
                model._offset[bone.Name] = ToNumerics(bone.OffsetMatrix);
                foreach (var w in bone.VertexWeights)
                {
                    if (w.VertexID >= 0 && w.VertexID < mesh.VertexCount && w.Weight > 0.0001f)
                    {
                        model._weights.Add((w.VertexID, bone.Name, w.Weight));
                    }
                }
            }

            // 节点层级（局部变换）
            model.WalkNode(scene.RootNode, null);

            // 映射"手指 + 节" → 骨骼名（大小写不敏感）
            for (var f = 0; f < FingerKeys.Length; f++)
            {
                for (var s = 0; s < SegmentKeys.Length; s++)
                {
                    var key = FingerKeys[f] + " " + SegmentKeys[s];
                    var found = model._offset.Keys.FirstOrDefault(n => n.StartsWith(key, StringComparison.OrdinalIgnoreCase));
                    model._fingerBones[f * 3 + s] = found;
                }
            }

            return model;
        }
        catch
        {
            return null;
        }
    }

    private void WalkNode(Node? node, string? parentName)
    {
        if (node is null)
        {
            return;
        }

        _nodes[node.Name] = (parentName, ToNumerics(node.Transform));
        foreach (var child in node.Children)
        {
            WalkNode(child, node.Name);
        }
    }

    /// <summary>
    /// 按五指的弯曲度（0..1，顺序：拇指/食指/中指/无名指/小指）更新蒙皮后的顶点位置。
    /// </summary>
    public void ApplyBends(IReadOnlyList<double> bends)
    {
        var rotations = new Dictionary<string, Matrix4x4>(StringComparer.Ordinal);
        for (var f = 0; f < 5; f++)
        {
            var bend = f < bends.Count ? Math.Clamp(bends[f], 0, 1) : 0;
            for (var s = 0; s < 3; s++)
            {
                var name = _fingerBones[f * 3 + s];
                if (name is null)
                {
                    continue;
                }

                var angle = (float)(bend * SegmentAngles[s] * Math.PI / 180.0);
                rotations[name] = Matrix4x4.CreateRotationX(angle);
            }
        }

        // 自根向下累乘世界矩阵
        var world = new Dictionary<string, Matrix4x4>(StringComparer.Ordinal);
        Matrix4x4 WorldOf(string name)
        {
            if (world.TryGetValue(name, out var cached))
            {
                return cached;
            }

            var local = _nodes.TryGetValue(name, out var node) ? node.Local : Matrix4x4.Identity;
            if (rotations.TryGetValue(name, out var extra))
            {
                local *= extra;
            }

            var parent = _nodes.TryGetValue(name, out var info) ? info.Parent : null;
            var result = parent is null ? local : local * WorldOf(parent);
            world[name] = result;
            return result;
        }

        // 预计算每根骨骼的 skin 矩阵：Offset × World
        var skin = new Dictionary<string, Matrix4x4>(StringComparer.Ordinal);
        foreach (var name in _offset.Keys)
        {
            skin[name] = _offset[name] * WorldOf(name);
        }

        var positions = _mesh.Positions;
        if (positions is null)
        {
            return;
        }

        var accum = new Vector3[_basePositions.Length];
        var weightSum = new float[_basePositions.Length];
        foreach (var (vertex, boneName, weight) in _weights)
        {
            if (!skin.TryGetValue(boneName, out var matrix))
            {
                continue;
            }

            var p = _basePositions[vertex];
            var transformed = Vector3.Transform(new Vector3((float)p.X, (float)p.Y, (float)p.Z), matrix);
            accum[vertex] += transformed * weight;
            weightSum[vertex] += weight;
        }

        var updated = new Point3DCollection(_basePositions.Length);
        for (var i = 0; i < _basePositions.Length; i++)
        {
            if (weightSum[i] > 0.0001f)
            {
                var v = accum[i] / weightSum[i];
                updated.Add(new Point3D(v.X, v.Y, v.Z));
            }
            else
            {
                updated.Add(_basePositions[i]);
            }
        }

        _mesh.Positions = updated;
    }

    private static Matrix4x4 ToNumerics(Matrix4x4 assimp)
    {
        // Assimp 的 Matrix4x4 与 System.Numerics.Matrix4x4 字段顺序一致
        return new Matrix4x4(
            assimp.A1, assimp.A2, assimp.A3, assimp.A4,
            assimp.B1, assimp.B2, assimp.B3, assimp.B4,
            assimp.C1, assimp.C2, assimp.C3, assimp.C4,
            assimp.D1, assimp.D2, assimp.D3, assimp.D4);
    }
}
''', encoding="utf-8")
print("created: Core/HandModel3D.cs")
