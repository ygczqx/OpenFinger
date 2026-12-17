using System;
using System.Windows.Media.Media3D;

namespace OpenFinger.Control.Preview;

/// <summary>
/// 手指正向运动学：用实测弯曲角 + 已知骨长，算出每节指骨和指尖的 3D 位置。
///
/// 为什么不用加速度计算位置：
///   加速度二次积分的误差 ∝ t² 增长。BMI160 零偏 2 mg、姿态误差 0.5° 时，
///   静止 1 秒就漂 5 cm，10 秒漂 5 m（实测见 .codex_temp/pos_drift_sim.py）。
///   而手指总长只有 8 cm，完全不可用。
///
/// 正向运动学只需要「姿态」，不需要「位置」：
///   指尖 = 指根 + 近节长·方向₁ + 中节长·方向₂ + 远节长·方向₃
///   每节方向由该关节的弯曲角决定，弯曲角来自 IMU 姿态（可观测、不漂移）。
///
/// 这是 SlimeVR HumanSkeleton 的做法，也是唯一可靠的方案。
/// </summary>
public static class FingerKinematics
{
    /// <summary>每根手指第一根骨骼的索引（拇指=2、食指=6、中指=11、无名指=16、小指=21）。</summary>
    public static readonly int[] FingerStartBone = { 2, 6, 11, 16, 21 };

    /// <summary>每根手指的骨节数（含掌骨/近节）。</summary>
    public static readonly int[] FingerBoneCount = { 4, 5, 5, 5, 5 };

    /// <summary>每根手指指尖 aux 骨骼（26..30）。</summary>
    public static readonly int[] FingerTipAuxBone = { 26, 27, 28, 29, 30 };

    /// <summary>
    /// 单根手指的正向运动学结果。
    /// </summary>
    public readonly record struct FingerResult(
        Point3D Base,           // 指根（掌指关节）
        Point3D[] Joints,       // 各关节位置（含指根，长度 = 骨节数）
        Point3D Tip,            // 指尖
        double TotalLength,     // 沿骨骼累加的长度
        double StraightLineDist // 指根到指尖的直线距离
    );

    /// <summary>
    /// 计算五指的正向运动学。
    /// </summary>
    /// <param name="right">是否右手。</param>
    /// <param name="curls">五指 curl（0=伸直，1=握拳）。</param>
    /// <param name="splays">五指 splay（-1..1），可为 null。</param>
    /// <returns>长度 5 的结果数组，顺序：拇指、食指、中指、无名指、小指。</returns>
    public static FingerResult[] Compute(bool right, IReadOnlyList<float> curls, IReadOnlyList<float>? splays = null)
    {
        // 复用 HandPose 的姿态插值 + 世界变换，保证和 3D 预览完全一致
        var local = HandPose.Evaluate(right, curls, splays);
        var world = HandPose.ComputeWorld(local);

        var results = new FingerResult[5];
        for (var finger = 0; finger < 5; finger++)
        {
            results[finger] = ComputeFinger(finger, world);
        }

        return results;
    }

    private static FingerResult ComputeFinger(int finger, BonePose[] world)
    {
        var start = FingerStartBone[finger];
        var count = FingerBoneCount[finger];

        // 关节位置 = 各骨骼的世界位置（BonePose.Position 是 Vector3D，转成 Point3D）
        var joints = new Point3D[count];
        for (var seg = 0; seg < count; seg++)
        {
            var p = world[start + seg].Position;
            joints[seg] = new Point3D(p.X, p.Y, p.Z);
        }

        var basePos = joints[0];

        // 沿骨骼累加长度
        var total = 0.0;
        for (var seg = 1; seg < count; seg++)
        {
            total += (joints[seg] - joints[seg - 1]).Length;
        }

        // 指尖：沿最后一节骨骼的方向外推一个骨长。
        //
        // 不用 aux 骨骼（26..30）—— 它在 open/fist 之间长度差异巨大
        // （8.25cm → 9.60cm），是 OpenVR 的"指尖标记点"而非真实骨节，
        // 线性插值会得到非单调的错误位置（实测 curl=0.5 时距离比 curl=1 还短）。
        var lastBone = start + count - 1;
        var dir = DirectionOf(world[lastBone]);

        // 最后一节的长度 = 倒数第二节的长度（同一根手指的末两节通常接近）
        var lastLen = count >= 2
            ? (joints[count - 1] - joints[count - 2]).Length
            : 0.02;

        var tip = joints[count - 1] + (dir * lastLen);
        total += lastLen;
        var straight = (tip - basePos).Length;

        return new FingerResult(basePos, joints, tip, total, straight);
    }

    /// <summary>
    /// 取骨骼的局部 Y 轴方向。
    /// OpenVR 骨骼沿局部 Y 轴延伸（指向下一节），旋转矩阵的第二列就是它。
    /// </summary>
    private static Vector3D DirectionOf(BonePose pose)
    {
        var q = pose.Rotation;
        var x = q.X;
        var y = q.Y;
        var z = q.Z;
        var w = q.W;

        // 旋转矩阵第二列（Y 轴）
        var dir = new Vector3D(
            2 * ((x * y) - (z * w)),
            1 - (2 * ((x * x) + (z * z))),
            2 * ((y * z) + (x * w)));

        if (dir.Length < 1e-6)
        {
            return new Vector3D(0, 1, 0);
        }

        dir.Normalize();
        return dir;
    }

    /// <summary>诊断用：一行文字描述。</summary>
    public static string Describe(FingerResult r)
    {
        var tip = r.Tip;
        return $"tip=({tip.X:F3}, {tip.Y:F3}, {tip.Z:F3}) 骨长={r.TotalLength * 100:F1}cm 直线={r.StraightLineDist * 100:F1}cm";
    }
}
