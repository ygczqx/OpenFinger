using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Color = System.Windows.Media.Color;

namespace OpenFinger.Control.Pages;

/// <summary>
/// 右手骨架预览。
/// 数据与驱动完全一致：直接用 HandSkeletonPose.h 里的 Valve Index 参考姿态
/// （张开 / 握拳两套 31 骨），按五指弯曲度做位置 lerp + 四元数 slerp，
/// 和驱动 HandSkeleton::Build 的行为相同。姿态表由 tools/gen_hand_pose_tables.py 生成。
/// </summary>
public partial class PreviewPage : UserControl
{
    private const int BoneCount = 31;

    // OpenVR 手部骨骼层级：0=root 1=wrist，2..25 五指各 4 节，26..30 为指尖 aux
    private static readonly int[] BoneParent =
    {
        -1, 0,
        1, 2, 3, 4,
        1, 6, 7, 8, 9,
        1, 11, 12, 13, 14,
        1, 16, 17, 18, 19,
        1, 21, 22, 23, 24,
        5, 10, 15, 20, 25,
    };

    private static readonly double[] FingerWidth = { 0.0150, 0.0128, 0.0120, 0.0112, 0.0102 };

    // 姿态表按米制给出，整体缩小一点方便放进视口
    private const double DisplayScale = 1.0;
    // 姿态表里整只手大致落在 x -0.05..0.04 / y -0.11..0.12 / z 0..0.17，绕 Z 翻 180° 让手指朝上
    private static readonly Vector3D HandCenter = new(0.0, 0.0, 0.080);

    private readonly double[] _curls = new double[5];
    private readonly BonePose[] _local = new BonePose[BoneCount];
    private readonly BonePose[] _world = new BonePose[BoneCount];

    private readonly List<BoneVisual> _boneVisuals = new();
    private BoneVisual? _wristVisual;
    private Model3DGroup? _handGroup;

    private readonly AxisAngleRotation3D _rotateY = new(new Vector3D(0, 1, 0), -25);
    private readonly AxisAngleRotation3D _rotateX = new(new Vector3D(1, 0, 0), 12);
    private bool _dragging;
    private Point _lastMouse;
    private Material _fingerMaterial = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x5A, 0x8F, 0xD8)));
    private Material _bodyMaterial = new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x3A, 0x48, 0x5C)));
    private bool _built;

    private readonly record struct BonePose(Vector3D Position, Quaternion Rotation);

    private sealed class BoneVisual
    {
        public required ScaleTransform3D Scale { get; init; }
        public required QuaternionRotation3D Rotation { get; init; }
        public required TranslateTransform3D Translation { get; init; }
    }

    public PreviewPage()
    {
        InitializeComponent();
        Loaded += (_, _) => EnsureBuilt();
    }

    /// <summary>由主窗口周期调用：按右手五指弯曲度更新姿态（0~1）。</summary>
    public void UpdateHand(IReadOnlyList<FingerRuntimeVm>? fingers)
    {
        try
        {
            EnsureBuilt();

            if (fingers is null || fingers.Count < 5)
            {
                return;
            }

            for (var i = 0; i < 5; i++)
            {
                _curls[i] = Math.Clamp(fingers[i].Bend, 0, 1);
            }

            UpdateSkeleton();
        }
        catch
        {
            // 预览只是辅助显示，任何异常都不应影响主界面
        }
    }

    private void OnHandMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _dragging = true;
        _lastMouse = e.GetPosition(HandHost);
        HandHost.CaptureMouse();
    }

    private void OnHandMouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _dragging = false;
        HandHost.ReleaseMouseCapture();
    }

    private void OnHandMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        var now = e.GetPosition(HandHost);
        var dx = now.X - _lastMouse.X;
        var dy = now.Y - _lastMouse.Y;
        _lastMouse = now;

        _rotateY.Angle += dx * 0.55;
        _rotateX.Angle = Math.Clamp(_rotateX.Angle + dy * 0.55, -85, 85);
    }

    private void EnsureBuilt()
    {
        if (_built)
        {
            return;
        }

        _built = true;

        if (TryFindResource("BrushPrimary") is Brush primary)
        {
            _fingerMaterial = new DiffuseMaterial(primary);
        }

        if (TryFindResource("BrushPanelAlt") is Brush panel)
        {
            _bodyMaterial = new DiffuseMaterial(panel);
        }

        HandViewport.Camera = new PerspectiveCamera(
            new Point3D(0.14, 0.09, 0.38),
            new Vector3D(-0.14, -0.09, -0.38),
            new Vector3D(0, 1, 0),
            40);

        var root = new Model3DGroup();
        root.Children.Add(new AmbientLight(Color.FromRgb(0x60, 0x6A, 0x76)));
        root.Children.Add(new DirectionalLight(Color.FromRgb(0xD0, 0xDA, 0xE6), new Vector3D(-0.4, -0.9, -0.6)));
        root.Children.Add(new DirectionalLight(Color.FromRgb(0x70, 0x80, 0x90), new Vector3D(0.6, -0.4, 0.7)));

        var rotateGroup = new Model3DGroup();
        var rotateTransform = new Transform3DGroup();
        rotateTransform.Children.Add(new RotateTransform3D(_rotateX));
        rotateTransform.Children.Add(new RotateTransform3D(_rotateY));
        rotateGroup.Transform = rotateTransform;

        var centerTransform = new Transform3DGroup();
        centerTransform.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), 180)));
        centerTransform.Children.Add(new TranslateTransform3D(
            -HandCenter.X * DisplayScale,
            -HandCenter.Y * DisplayScale,
            -HandCenter.Z * DisplayScale));
        var centerer = new Model3DGroup { Transform = centerTransform };

        _handGroup = new Model3DGroup();
        centerer.Children.Add(_handGroup);
        rotateGroup.Children.Add(centerer);
        root.Children.Add(rotateGroup);

        HandViewport.Children.Add(new ModelVisual3D { Content = root });

        BuildScene();
        UpdateSkeleton();
    }

    /// <summary>建 31 根骨骼的视觉对象；之后每帧只改变换，不重建几何。</summary>
    private void BuildScene()
    {
        if (_handGroup is null)
        {
            return;
        }

        _handGroup.Children.Clear();
        _boneVisuals.Clear();

        var mesh = UnitBoxMesh();

        // 腕骨：单独一个扁盒子，用腕部自身旋转
        _wristVisual = CreateVisual(mesh, _bodyMaterial, 0.052 * DisplayScale, 0.030 * DisplayScale, 0.024 * DisplayScale);
        _handGroup.Children.Add(CreateModel(mesh, _bodyMaterial, _wristVisual));

        for (var bone = 2; bone < BoneCount; bone++)
        {
            var width = BoneWidth(bone);
            var visual = CreateVisual(mesh, _fingerMaterial, width * DisplayScale, 1.0, width * 0.72 * DisplayScale);
            _boneVisuals.Add(visual);
            _handGroup.Children.Add(CreateModel(mesh, _fingerMaterial, visual));
        }
    }

    private static GeometryModel3D CreateModel(MeshGeometry3D mesh, Material material, BoneVisual visual)
    {
        var model = new GeometryModel3D(mesh, material);
        var transform = new Transform3DGroup();
        transform.Children.Add(visual.Scale);
        transform.Children.Add(new RotateTransform3D(visual.Rotation));
        transform.Children.Add(visual.Translation);
        model.Transform = transform;
        return model;
    }

    private static BoneVisual CreateVisual(MeshGeometry3D mesh, Material material, double width, double length, double depth)
    {
        _ = mesh;
        _ = material;
        return new BoneVisual
        {
            Scale = new ScaleTransform3D(width, length, depth),
            Rotation = new QuaternionRotation3D(Quaternion.Identity),
            Translation = new TranslateTransform3D(),
        };
    }

    private void UpdateSkeleton()
    {
        if (_handGroup is null)
        {
            return;
        }

        EvaluatePoses(HandPoseTables.RightOpen, HandPoseTables.RightFist);
        ComputeWorldPoses();

        // 腕骨
        if (_wristVisual is not null)
        {
            var wrist = _world[1];
            _wristVisual.Scale.ScaleY = 0.030 * DisplayScale;
            _wristVisual.Scale.ScaleX = 0.052 * DisplayScale;
            _wristVisual.Scale.ScaleZ = 0.024 * DisplayScale;
            _wristVisual.Rotation.Quaternion = wrist.Rotation;
            SetTranslation(_wristVisual.Translation, wrist.Position);
        }

        for (var bone = 2; bone < BoneCount; bone++)
        {
            var visual = _boneVisuals[bone - 2];
            var parent = BoneParent[bone];
            var from = _world[parent].Position;
            var to = _world[bone].Position;
            var delta = to - from;
            var length = delta.Length;

            if (length < 1e-6)
            {
                visual.Scale.ScaleY = 0.0001;
                continue;
            }

            visual.Scale.ScaleY = length;
            visual.Scale.ScaleX = BoneWidth(bone) * DisplayScale;
            visual.Scale.ScaleZ = BoneWidth(bone) * 0.72 * DisplayScale;
            visual.Rotation.Quaternion = RotationFromUp(delta / length);
            SetTranslation(visual.Translation, from);
        }
    }

    private void EvaluatePoses(float[] open, float[] fist)
    {
        for (var bone = 0; bone < BoneCount; bone++)
        {
            var finger = FingerOf(bone);
            var t = finger < 0 ? 0.0 : _curls[finger];

            var o = bone * 8;
            var position = new Vector3D(
                Lerp(open[o], fist[o], t),
                Lerp(open[o + 1], fist[o + 1], t),
                Lerp(open[o + 2], fist[o + 2], t)) * DisplayScale;

            var openRotation = new Quaternion(open[o + 5], open[o + 6], open[o + 7], open[o + 4]);
            var fistRotation = new Quaternion(fist[o + 5], fist[o + 6], fist[o + 7], fist[o + 4]);
            _local[bone] = new BonePose(position, Slerp(openRotation, fistRotation, t));
        }
    }

    private void ComputeWorldPoses()
    {
        for (var bone = 0; bone < BoneCount; bone++)
        {
            var parent = BoneParent[bone];
            if (parent < 0)
            {
                _world[bone] = _local[bone];
                continue;
            }

            var parentPose = _world[parent];
            var rotated = Rotate(parentPose.Rotation, _local[bone].Position);
            _world[bone] = new BonePose(
                parentPose.Position + rotated,
                Quaternion.Multiply(parentPose.Rotation, _local[bone].Rotation));
        }
    }

    private static int FingerOf(int bone)
    {
        if (bone >= 2 && bone <= 5) return 0;
        if (bone >= 6 && bone <= 10) return 1;
        if (bone >= 11 && bone <= 15) return 2;
        if (bone >= 16 && bone <= 20) return 3;
        if (bone >= 21 && bone <= 25) return 4;
        if (bone >= 26 && bone <= 30) return bone - 26;
        return -1;
    }

    private static double BoneWidth(int bone)
    {
        var finger = FingerOf(bone);
        if (finger < 0)
        {
            return 0.012;
        }

        // 越往指节越细
        var index = bone - (finger == 0 ? 2 : finger == 1 ? 6 : finger == 2 ? 11 : finger == 3 ? 16 : 21);
        if (bone >= 26)
        {
            return 0.005;
        }

        var taper = 1.0 - (Math.Clamp(index, 0, 3) * 0.12);
        return FingerWidth[finger] * taper;
    }

    private static void SetTranslation(TranslateTransform3D transform, Vector3D position)
    {
        transform.OffsetX = position.X;
        transform.OffsetY = position.Y;
        transform.OffsetZ = position.Z;
    }

    private static Quaternion RotationFromUp(Vector3D direction)
    {
        var up = new Vector3D(0, 1, 0);
        var dot = Vector3D.DotProduct(up, direction);
        if (dot > 0.9999)
        {
            return Quaternion.Identity;
        }

        if (dot < -0.9999)
        {
            return new Quaternion(new Vector3D(1, 0, 0), 180);
        }

        var axis = Vector3D.CrossProduct(up, direction);
        axis.Normalize();
        return new Quaternion(axis, Math.Acos(dot) * 180.0 / Math.PI);
    }

    private static Vector3D Rotate(Quaternion rotation, Vector3D vector)
    {
        var q = new Vector3D(rotation.X, rotation.Y, rotation.Z);
        var uv = Vector3D.CrossProduct(q, vector);
        var uuv = Vector3D.CrossProduct(q, uv);
        return vector + ((uv * rotation.W) + uuv) * 2.0;
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    private static Quaternion Slerp(Quaternion a, Quaternion b, double t)
    {
        var dot = a.W * b.W + a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        if (dot < 0)
        {
            b = new Quaternion(-b.X, -b.Y, -b.Z, -b.W);
            dot = -dot;
        }

        double wa;
        double wb;
        if (dot > 0.9995)
        {
            wa = 1.0 - t;
            wb = t;
        }
        else
        {
            var theta = Math.Acos(Math.Clamp(dot, -1.0, 1.0));
            var sinTheta = Math.Sin(theta);
            wa = Math.Sin((1.0 - t) * theta) / sinTheta;
            wb = Math.Sin(t * theta) / sinTheta;
        }

        var result = new Quaternion(
            (float)(wa * a.X + wb * b.X),
            (float)(wa * a.Y + wb * b.Y),
            (float)(wa * a.Z + wb * b.Z),
            (float)(wa * a.W + wb * b.W));
        result.Normalize();
        return result;
    }

    /// <summary>单位盒子：X/Z 居中，Y 从 0 到 1（方便沿骨长缩放）。</summary>
    private static MeshGeometry3D UnitBoxMesh()
    {
        var mesh = new MeshGeometry3D();
        var positions = new Point3DCollection();
        var indices = new Int32Collection();
        var normals = new Vector3DCollection();

        void Quad(Point3D a, Point3D b, Point3D c, Point3D d, Vector3D n)
        {
            var i0 = positions.Count;
            positions.Add(a);
            positions.Add(b);
            positions.Add(c);
            positions.Add(d);
            for (var i = 0; i < 4; i++)
            {
                normals.Add(n);
            }

            indices.Add(i0);
            indices.Add(i0 + 1);
            indices.Add(i0 + 2);
            indices.Add(i0);
            indices.Add(i0 + 2);
            indices.Add(i0 + 3);
        }

        Quad(new Point3D(-0.5, 1, -0.5), new Point3D(0.5, 1, -0.5), new Point3D(0.5, 1, 0.5), new Point3D(-0.5, 1, 0.5), new Vector3D(0, 1, 0));
        Quad(new Point3D(-0.5, 0, 0.5), new Point3D(0.5, 0, 0.5), new Point3D(0.5, 0, -0.5), new Point3D(-0.5, 0, -0.5), new Vector3D(0, -1, 0));
        Quad(new Point3D(0.5, 0, -0.5), new Point3D(0.5, 1, -0.5), new Point3D(-0.5, 1, -0.5), new Point3D(-0.5, 0, -0.5), new Vector3D(0, 0, -1));
        Quad(new Point3D(-0.5, 0, 0.5), new Point3D(-0.5, 1, 0.5), new Point3D(0.5, 1, 0.5), new Point3D(0.5, 0, 0.5), new Vector3D(0, 0, 1));
        Quad(new Point3D(-0.5, 0, -0.5), new Point3D(-0.5, 1, -0.5), new Point3D(-0.5, 1, 0.5), new Point3D(-0.5, 0, 0.5), new Vector3D(-1, 0, 0));
        Quad(new Point3D(0.5, 0, 0.5), new Point3D(0.5, 1, 0.5), new Point3D(0.5, 1, -0.5), new Point3D(0.5, 0, -0.5), new Vector3D(1, 0, 0));

        mesh.Positions = positions;
        mesh.TriangleIndices = indices;
        mesh.Normals = normals;
        return mesh;
    }
}
