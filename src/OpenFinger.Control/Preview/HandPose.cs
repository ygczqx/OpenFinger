using System.Windows.Media.Media3D;

namespace OpenFinger.Control.Preview;

public readonly record struct BonePose(Vector3D Position, Quaternion Rotation);

/// <summary>
/// 与驱动同一套 31 骨姿态：OpenVR 骨骼顺序 + Valve Index 张开/握拳参考姿态。
/// 预览和 SteamVR 里看到的手因此保持一致。
/// </summary>
public static class HandPose
{
    public const int BoneCount = 31;

    /// <summary>OpenVR 手部骨骼层级：0=root 1=wrist，2..25 五指，26..30 指尖 aux。</summary>
    public static readonly int[] Parent =
    {
        -1, 0,
        1, 2, 3, 4,
        1, 6, 7, 8, 9,
        1, 11, 12, 13, 14,
        1, 16, 17, 18, 19,
        1, 21, 22, 23, 24,
        5, 10, 15, 20, 25,
    };

    public static int FingerOf(int bone)
    {
        if (bone >= 2 && bone <= 5) return 0;
        if (bone >= 6 && bone <= 10) return 1;
        if (bone >= 11 && bone <= 15) return 2;
        if (bone >= 16 && bone <= 20) return 3;
        if (bone >= 21 && bone <= 25) return 4;
        if (bone >= 26 && bone <= 30) return bone - 26;
        return -1;
    }

    /// <summary>
    /// 按五指 curl（0=张开，1=握拳）在 open/fist 参考姿态之间插值。
    /// splays 非空时，再给每根手指的掌骨叠一次左右张开旋转（-1..1），
    /// 和驱动 HandSkeleton 的做法一致：掌骨转，整根手指跟着摆。
    /// </summary>
    public static BonePose[] Evaluate(
        bool right,
        IReadOnlyList<float> curls,
        IReadOnlyList<float>? splays = null)
    {
        var open = right ? HandPoseTables.RightOpen : HandPoseTables.LeftOpen;
        var fist = right ? HandPoseTables.RightFist : HandPoseTables.LeftFist;

        var result = new BonePose[BoneCount];
        for (var bone = 0; bone < BoneCount; bone++)
        {
            var finger = FingerOf(bone);
            var t = finger < 0 ? 0.0 : Math.Clamp(curls.Count > finger ? curls[finger] : 0f, 0f, 1f);

            var offset = bone * 8;
            var position = new Vector3D(
                Lerp(open[offset], fist[offset], t),
                Lerp(open[offset + 1], fist[offset + 1], t),
                Lerp(open[offset + 2], fist[offset + 2], t));

            var openRotation = new Quaternion(open[offset + 5], open[offset + 6], open[offset + 7], open[offset + 4]);
            var fistRotation = new Quaternion(fist[offset + 5], fist[offset + 6], fist[offset + 7], fist[offset + 4]);
            var rotation = Slerp(openRotation, fistRotation, t);

            if (splays is not null && finger >= 0 && IsMetacarpal(bone, finger))
            {
                var splay = Math.Clamp(splays.Count > finger ? splays[finger] : 0f, -1f, 1f);
                // 弯曲越大，张开越小：单颗 IMU 的 curl 会漏进 splay，不压就会随手一弯往两边甩
                splay *= 1.0f - (0.85f * (float)t);
                if (Math.Abs(splay) > 0.01f)
                {
                    // 与驱动一致：绕掌骨本地轴旋转（本地坐标系右乘，不是父系左乘）。
                    // 四指掌骨本地 Y 接近掌面法线；拇指例外，本地 Z 才接近法线且方向相反，
                    // 所以拇指用本地 -Z，保证和四指绕同一空间轴、同向张开。
                    var splayRotation = new Quaternion(
                        SplayAxisOf(finger),
                        splay * SplayDegreesPerUnit);
                    rotation = Quaternion.Multiply(rotation, splayRotation);
                }
            }

            result[bone] = new BonePose(position, rotation);
        }

        return result;
    }

    /// <summary>每单位 splay 对应的掌骨旋转角度（与驱动 HandSkeleton 保持一致）。</summary>
    public const double SplayDegreesPerUnit = 18.0;

    /// <summary>
    /// 掌骨本地张开轴：四指绕本地 Y，拇指绕本地 -Z（见驱动 HandSkeleton.cpp 同款定义）。
    /// </summary>
    public static Vector3D SplayAxisOf(int finger)
    {
        return finger == 0 ? new Vector3D(0, 0, -1) : new Vector3D(0, 1, 0);
    }

    /// <summary>该骨骼是否是所属手指的掌骨（2/6/11/16/21）。</summary>
    private static bool IsMetacarpal(int bone, int finger)
    {
        return bone == MetacarpalOf(finger);
    }

    /// <summary>第 finger 根手指的掌骨索引。</summary>
    public static int MetacarpalOf(int finger)
    {
        return finger switch
        {
            0 => 2,    // thumb0
            1 => 6,    // index0
            2 => 11,   // middle0
            3 => 16,   // ring0
            _ => 21,   // pinky0
        };
    }

    /// <summary>把局部变换合成为世界变换。</summary>
    public static BonePose[] ComputeWorld(BonePose[] local)
    {
        var world = new BonePose[BoneCount];
        for (var bone = 0; bone < BoneCount; bone++)
        {
            var parent = Parent[bone];
            if (parent < 0)
            {
                world[bone] = local[bone];
                continue;
            }

            var parentPose = world[parent];
            var rotated = Rotate(parentPose.Rotation, local[bone].Position);
            world[bone] = new BonePose(
                parentPose.Position + rotated,
                Quaternion.Multiply(parentPose.Rotation, local[bone].Rotation));
        }

        return world;
    }

    /// <summary>
    /// 张开姿态下的手掌基向量（模型空间）：
    /// X = 小指掌骨指向食指掌骨（掌心横向），Y = 手腕指向中指指尖，Z = X × Y（掌面法线）。
    /// </summary>
    public static (Vector3D X, Vector3D Y, Vector3D Z, Point3D Wrist) HandBasis(bool right)
    {
        var world = ComputeRestWorld(right);

        var wrist = PositionOf(world[1]);
        var middleTip = PositionOf(world[14]);
        var indexMeta = PositionOf(world[6]);
        var pinkyMeta = PositionOf(world[21]);

        var y = middleTip - wrist;
        var across = indexMeta - pinkyMeta;
        if (y.Length < 1e-6)
        {
            y = new Vector3D(0, 1, 0);
        }

        if (across.Length < 1e-6)
        {
            across = new Vector3D(1, 0, 0);
        }

        y.Normalize();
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

    /// <summary>
    /// 中指指根（MiddleFinger1 起点，即掌指关节 / 指根）在模型空间的位置。
    /// 取的是掌骨末端，手指弯曲时它跟着手掌走、不会被手指姿态带偏，适合当预览的旋转中心。
    /// </summary>
    public static Point3D MiddleFingerRoot(bool right)
    {
        var world = ComputeRestWorld(right);
        var p = PositionOf(world[MiddleFingerRootBone]);
        return new Point3D(p.X, p.Y, p.Z);
    }

    /// <summary>中指指根的骨骼序号（MiddleFinger1，近节指骨起点）。</summary>
    public const int MiddleFingerRootBone = 12;

    /// <summary>张开姿态下的世界矩阵（静止参考姿态）。</summary>
    private static Mat4[] ComputeRestWorld(bool right)
    {
        var local = Evaluate(right, Array.Empty<float>());
        var world = new Mat4[BoneCount];
        var localMatrices = new Mat4[BoneCount];
        for (var bone = 0; bone < BoneCount; bone++)
        {
            var q = local[bone].Rotation;
            var p = local[bone].Position;
            localMatrices[bone] = Mat4.FromQuaternionTranslation(q.X, q.Y, q.Z, q.W, p.X, p.Y, p.Z);
        }

        for (var bone = 0; bone < BoneCount; bone++)
        {
            var parent = Parent[bone];
            world[bone] = parent < 0
                ? localMatrices[bone]
                : Mat4.Multiply(world[parent], localMatrices[bone]);
        }

        return world;
    }

    private static Vector3D PositionOf(Mat4 m) => new(m[0, 3], m[1, 3], m[2, 3]);

    public static Matrix3D ToMatrix(BonePose pose)
    {
        var q = pose.Rotation;
        var x = q.X;
        var y = q.Y;
        var z = q.Z;
        var w = q.W;

        return new Matrix3D(
            1 - (2 * ((y * y) + (z * z))), 2 * ((x * y) + (z * w)), 2 * ((x * z) - (y * w)), 0,
            2 * ((x * y) - (z * w)), 1 - (2 * ((x * x) + (z * z))), 2 * ((y * z) + (x * w)), 0,
            2 * ((x * z) + (y * w)), 2 * ((y * z) - (x * w)), 1 - (2 * ((x * x) + (y * y))), 0,
            pose.Position.X, pose.Position.Y, pose.Position.Z, 1);
    }

    private static double Lerp(double a, double b, double t) => a + ((b - a) * t);

    private static Vector3D Rotate(Quaternion rotation, Vector3D vector)
    {
        var q = new Vector3D(rotation.X, rotation.Y, rotation.Z);
        var uv = Vector3D.CrossProduct(q, vector);
        var uuv = Vector3D.CrossProduct(q, uv);
        return vector + (((uv * rotation.W) + uuv) * 2.0);
    }

    private static Quaternion Slerp(Quaternion a, Quaternion b, double t)
    {
        var dot = (a.W * b.W) + (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);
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
            (float)((wa * a.X) + (wb * b.X)),
            (float)((wa * a.Y) + (wb * b.Y)),
            (float)((wa * a.Z) + (wb * b.Z)),
            (float)((wa * a.W) + (wb * b.W)));
        result.Normalize();
        return result;
    }
}
