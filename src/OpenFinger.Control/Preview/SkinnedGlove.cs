using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace OpenFinger.Control.Preview;

/// <summary>
/// 带 CPU 蒙皮的手套模型：用 31 骨姿态每帧重算顶点，贴到 WPF 的 MeshGeometry3D 上。
///
/// 蒙皮矩阵全部用 Mat4（列向量约定）计算，和 glTF 一致：
///   p' = jointWorld · IBM · p
///
/// 姿态是"相对张开姿态的局部增量"，直接挂在模型的绑定关节上：
///   Δ = openLocal⁻¹ · poseLocal      （关节局部空间）
///   modelLocal = bindLocal · Δ
///   world = world(parent) · modelLocal
/// 张开姿态时 Δ = I，world 就是绑定骨架，skin = world · IBM = I，回到绑定姿态。
/// </summary>
public sealed class SkinnedGlove
{
    private const int BoneCount = HandPose.BoneCount;

    private readonly GlbLoader.GlbModel _model;
    private readonly bool _right;
    private readonly MeshGeometry3D _mesh;
    private readonly Point3D[] _bindPositions;
    private readonly Vector3D[] _bindNormals;
    private readonly double[][] _inverseBind;
    private readonly double[][] _bindJointLocal;
    private readonly int[] _jointParent;
    private readonly Mat4[] _openLocalInverse = new Mat4[BoneCount];
    private readonly Mat4[] _alignment = new Mat4[BoneCount];
    private readonly (double X, double Y, double Z)[] _bindTranslation = new (double, double, double)[BoneCount];
    private readonly Mat4[] _skinMatrices = new Mat4[BoneCount];
    private readonly Point3D[] _skinnedPositions;
    private readonly Vector3D[] _skinnedNormals;
    private readonly Mat4[] _world = new Mat4[BoneCount];

    public GeometryModel3D GeometryModel { get; }

    public int VertexCount => _bindPositions.Length;

    /// <summary>张开与握拳两种姿态的联合包围盒，用于固定相机取景。</summary>
    public Rect3D FitBounds { get; }

    /// <summary>最近一次姿态里每根骨骼的世界变换（列向量约定）。</summary>
    public IReadOnlyList<Mat4> WorldMatrices => _world;

    /// <summary>
    /// 模型空间下的手掌基向量（用张开姿态计算）：
    /// X = 掌心横向，Y = 手腕→中指指尖，Z = X × Y（掌面法线），Wrist = 模型空间的腕部位置。
    /// 用模型自己的骨骼算，才能和网格坐标对齐。
    /// </summary>
    public (Vector3D X, Vector3D Y, Vector3D Z, Point3D Wrist) FrameBasis { get; private set; }

    public SkinnedGlove(GlbLoader.GlbModel model, Material material, bool right)
    {
        _model = model;
        _right = right;

        _bindPositions = model.Positions.ToArray();
        _bindNormals = model.Normals.Count == model.Positions.Count
            ? model.Normals.ToArray()
            : Enumerable.Repeat(new Vector3D(0, 0, 1), model.Positions.Count).ToArray();

        _inverseBind = model.InverseBindMatrices.Length == BoneCount
            ? model.InverseBindMatrices
            : Enumerable.Range(0, BoneCount).Select(_ => Mat4.Identity().M).ToArray();

        _bindJointLocal = model.BindJointLocal.Length == BoneCount
            ? model.BindJointLocal
            : Enumerable.Range(0, BoneCount).Select(_ => Mat4.Identity().M).ToArray();

        _jointParent = model.JointParent.Length == BoneCount
            ? model.JointParent
            : HandPose.Parent;

        _skinnedPositions = new Point3D[_bindPositions.Length];
        _skinnedNormals = new Vector3D[_bindPositions.Length];

        var openLocal = HandPose.Evaluate(right, Array.Empty<float>());
        for (var bone = 0; bone < BoneCount; bone++)
        {
            var openMatrix = ToLocalMatrix(openLocal[bone]);
            _openLocalInverse[bone] = openMatrix.InverseRigid();

            var bind = Mat4.FromArray(_bindJointLocal[bone]);
            _bindTranslation[bone] = (bind[0, 3], bind[1, 3], bind[2, 3]);

            // 骨骼轴向对齐：Aligment = 模型绑定旋转 × 驱动张开旋转⁻¹
            // 这样把驱动姿态的旋转套进来时，会用模型自己的骨骼坐标系。
            _alignment[bone] = Mat4.Multiply(RotationOnly(bind), RotationOnly(openMatrix).InverseRigid());
        }

        _mesh = new MeshGeometry3D
        {
            TriangleIndices = model.Indices,
            TextureCoordinates = model.TextureCoordinates,
        };

        for (var i = 0; i < _bindPositions.Length; i++)
        {
            _mesh.Positions.Add(_bindPositions[i]);
            _mesh.Normals.Add(_bindNormals[i]);
        }

        GeometryModel = new GeometryModel3D(_mesh, material);

        // 取景框用张开 + 握拳的并集，避免弯曲时手忽远忽近
        ApplyPose(new[] { 0f, 0f, 0f, 0f, 0f });
        FrameBasis = ComputeFrameBasis();
        var bounds = CurrentBounds();
        ApplyPose(new[] { 1f, 1f, 1f, 1f, 1f });
        bounds.Union(CurrentBounds());
        ApplyPose(new[] { 0f, 0f, 0f, 0f, 0f });
        FitBounds = bounds;
    }

    private static Mat4 RotationOnly(Mat4 matrix)
    {
        var result = Mat4.Identity();
        for (var row = 0; row < 3; row++)
        {
            for (var col = 0; col < 3; col++)
            {
                result[row, col] = matrix[row, col];
            }
        }

        return result;
    }

    private static Mat4 ToLocalMatrix(BonePose pose)
    {
        var q = pose.Rotation;
        var p = pose.Position;
        return Mat4.FromQuaternionTranslation(q.X, q.Y, q.Z, q.W, p.X, p.Y, p.Z);
    }

    private (Vector3D X, Vector3D Y, Vector3D Z, Point3D Wrist) ComputeFrameBasis()
    {
        // 骨骼链的方向和网格实际朝向不一致，这里按顶点权重统计每个关节的重心，
        // 用重心之间的方向作为基向量，才能和渲染出来的手指方向吻合。
        var centroids = ComputeJointCentroids();

        Vector3D Centroid(int bone) => centroids.TryGetValue(bone, out var c) ? c : new Vector3D(0, 0, 0);

        var wrist = Centroid(1);
        var middleTip = Centroid(14);
        var indexMeta = Centroid(6);
        var pinkyMeta = Centroid(21);

        var y = middleTip - wrist;
        if (y.Length < 1e-6)
        {
            y = new Vector3D(0, 1, 0);
        }

        y.Normalize();

        var across = indexMeta - pinkyMeta;
        if (across.Length < 1e-6)
        {
            across = new Vector3D(1, 0, 0);
        }

        var x = across - (Vector3D.DotProduct(across, y) * y);
        if (x.Length < 1e-6)
        {
            x = Vector3D.CrossProduct(y, new Vector3D(0, 0, 1));
        }

        x.Normalize();
        var z = Vector3D.CrossProduct(x, y);
        z.Normalize();
        return (x, y, z, new Point3D(wrist.X, wrist.Y, wrist.Z));
    }

    private Dictionary<int, Vector3D> ComputeJointCentroids()
    {
        var sums = new Dictionary<int, (double X, double Y, double Z, double W)>();
        var joints = _model.JointIndices;
        var weights = _model.JointWeights;
        var hasSkin = joints.Length >= _bindPositions.Length * 4 && weights.Length >= _bindPositions.Length * 4;

        // 用“当前姿态”的顶点（而不是绑定姿态）：屏幕上显示的是变形后的网格，
        // 用绑定顶点算出来的基向量和实际看到的朝向不一致。
        for (var vertex = 0; vertex < _skinnedPositions.Length; vertex++)
        {
            var position = _skinnedPositions[vertex];
            var bestJoint = -1;
            var bestWeight = 0.0;

            if (hasSkin)
            {
                for (var influence = 0; influence < 4; influence++)
                {
                    var index = (vertex * 4) + influence;
                    var weight = weights[index];
                    if (weight > bestWeight)
                    {
                        bestWeight = weight;
                        bestJoint = joints[index];
                    }
                }
            }

            if (bestJoint < 0 || bestWeight < 0.25)
            {
                bestJoint = 1;
            }

            var entry = sums.TryGetValue(bestJoint, out var s) ? s : (0, 0, 0, 0);
            sums[bestJoint] = (entry.X + position.X, entry.Y + position.Y, entry.Z + position.Z, entry.W + 1);
        }

        var result = new Dictionary<int, Vector3D>();
        foreach (var pair in sums)
        {
            if (pair.Value.W <= 0)
            {
                continue;
            }

            result[pair.Key] = new Vector3D(
                pair.Value.X / pair.Value.W,
                pair.Value.Y / pair.Value.W,
                pair.Value.Z / pair.Value.W);
        }

        return result;
    }

    private Rect3D CurrentBounds()
    {
        var bounds = Rect3D.Empty;
        foreach (var position in _skinnedPositions)
        {
            bounds.Union(position);
        }

        return bounds;
    }

    /// <summary>应用五指 curl（0=张开，1=握拳），可选左右张开 splays（-1..1）。</summary>
    public void ApplyPose(IReadOnlyList<float> curls, IReadOnlyList<float>? splays = null)
    {
        var local = HandPose.Evaluate(_right, curls, splays);

        var modelLocal = new Mat4[BoneCount];
        var world = new Mat4[BoneCount];
        for (var bone = 0; bone < BoneCount; bone++)
        {
            // 直接用驱动姿态表的关节旋转，平移保留模型骨长，不做任何轴向对齐
            var q = local[bone].Rotation;
            var t = _bindTranslation[bone];
            modelLocal[bone] = Mat4.FromQuaternionTranslation(q.X, q.Y, q.Z, q.W, t.X, t.Y, t.Z);
        }

        for (var bone = 0; bone < BoneCount; bone++)
        {
            var parent = _jointParent[bone];
            world[bone] = parent >= 0 && parent < BoneCount
                ? Mat4.Multiply(world[parent], modelLocal[bone])
                : modelLocal[bone];
            _skinMatrices[bone] = Mat4.Multiply(world[bone], Mat4.FromArray(_inverseBind[bone]));
            _world[bone] = world[bone];
        }

        var joints = _model.JointIndices;
        var weights = _model.JointWeights;
        var hasSkin = joints.Length >= _bindPositions.Length * 4 && weights.Length >= _bindPositions.Length * 4;

        for (var vertex = 0; vertex < _bindPositions.Length; vertex++)
        {
            if (!hasSkin)
            {
                _skinnedPositions[vertex] = _bindPositions[vertex];
                _skinnedNormals[vertex] = _bindNormals[vertex];
                continue;
            }

            var bind = _bindPositions[vertex];
            var normal = _bindNormals[vertex];
            double px = 0, py = 0, pz = 0;
            double nx = 0, ny = 0, nz = 0;
            double weightSum = 0;

            for (var influence = 0; influence < 4; influence++)
            {
                var index = (vertex * 4) + influence;
                var weight = weights[index];
                if (weight <= 0.0001f)
                {
                    continue;
                }

                var joint = joints[index];
                if (joint >= BoneCount)
                {
                    continue;
                }

                weightSum += weight;
                var skin = _skinMatrices[joint];
                var (x, y, z) = skin.TransformPoint(bind.X, bind.Y, bind.Z);
                px += x * weight;
                py += y * weight;
                pz += z * weight;

                var (dx, dy, dz) = skin.TransformDirection(normal.X, normal.Y, normal.Z);
                nx += dx * weight;
                ny += dy * weight;
                nz += dz * weight;
            }

            // 这个模型的权重没有归一化（四个权重之和可能到 1.4），必须自己除一下
            if (weightSum > 1e-6)
            {
                px /= weightSum;
                py /= weightSum;
                pz /= weightSum;
                nx /= weightSum;
                ny /= weightSum;
                nz /= weightSum;
            }

            _skinnedPositions[vertex] = new Point3D(px, py, pz);
            var length = Math.Sqrt((nx * nx) + (ny * ny) + (nz * nz));
            _skinnedNormals[vertex] = length > 1e-9
                ? new Vector3D(nx / length, ny / length, nz / length)
                : normal;
        }

        var positions = _mesh.Positions;
        var normals = _mesh.Normals;
        for (var i = 0; i < positions.Count; i++)
        {
            positions[i] = _skinnedPositions[i];
            normals[i] = _skinnedNormals[i];
        }
    }

    public Rect3D GetBindBounds()
    {
        var bounds = Rect3D.Empty;
        foreach (var position in _bindPositions)
        {
            bounds.Union(position);
        }

        return bounds;
    }
}
