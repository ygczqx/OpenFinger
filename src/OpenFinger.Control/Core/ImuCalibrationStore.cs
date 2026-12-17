using System.IO;
using System.Text.Json;

namespace OpenFinger.Control.Core;

/// <summary>单根手指的 IMU 校准结果。</summary>
public sealed class ImuFingerCalibration
{
    /// <summary>这根手指是否参与校准（没装 IMU 或某一步没采到数据时为 false）。</summary>
    public bool Valid { get; set; } = true;

    /// <summary>手指伸直时 hand⁻¹ × finger 的四元数，用来消掉 IMU 安装角。</summary>
    public double RefW { get; set; } = 1.0;
    public double RefX { get; set; }
    public double RefY { get; set; }
    public double RefZ { get; set; }

    /// <summary>
    /// 建立 Ref 参考姿态时的手背 IMU 原始姿态（世界系，v8 及更早使用）。
    /// </summary>
    public double RefHandW { get; set; }
    public double RefHandX { get; set; }
    public double RefHandY { get; set; }
    public double RefHandZ { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasRefHand =>
        (RefHandW * RefHandW) + (RefHandX * RefHandX) + (RefHandY * RefHandY) + (RefHandZ * RefHandZ) > 1e-6;

    /// <summary>
    /// v9：手指伸直时「手指 IMU 机体系 → 手背 IMU 机体系」的物理安装旋转 R_m。
    /// 由校准时的转腕数据（两颗 IMU 角速度向量配对）解算，不含世界 yaw 基准，
    /// 用于陀螺差分积分 rel(t)=conj(Δh)⊗rel(t-1)⊗Δf 的初始挂载。
    /// 全 0 表示旧版存档，运行时回退到 v8 的绝对姿态 + yaw 偏置补偿路径。
    /// </summary>
    public double MountW { get; set; } = 1.0;
    public double MountX { get; set; }
    public double MountY { get; set; }
    public double MountZ { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasMount =>
        (MountW * MountW) + (MountX * MountX) + (MountY * MountY) + (MountZ * MountZ) > 1e-6;

    /// <summary>
    /// v10：手背 IMU 机体系里的手指弯曲轴（单位向量）。由「握拳」校准时
    /// 手指陀螺仪角速度方向估计，运行时把手指/手背角速度分别投影到映射后的轴上做差分积分。
    /// 全 0 表示旧版存档，运行时回退旧算法。
    /// </summary>
    public double GyroAxisX { get; set; }
    public double GyroAxisY { get; set; }
    public double GyroAxisZ { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasGyroAxis =>
        (GyroAxisX * GyroAxisX) + (GyroAxisY * GyroAxisY) + (GyroAxisZ * GyroAxisZ) > 1e-6;

    /// <summary>v10：手背 IMU 机体系里的张开轴（单位向量，垂直于弯曲轴）。全 0 表示未标定。</summary>
    public double GyroSplayAxisX { get; set; }
    public double GyroSplayAxisY { get; set; }
    public double GyroSplayAxisZ { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasGyroSplayAxis =>
        (GyroSplayAxisX * GyroSplayAxisX) + (GyroSplayAxisY * GyroSplayAxisY)
        + (GyroSplayAxisZ * GyroSplayAxisZ) > 1e-6;

    /// <summary>
    /// v10：校准时「手指伸直」姿态下，加速度计重力方向绕弯曲轴的原始倾斜角（度）。
    /// 运行时倾斜度 = 原始倾斜角 - 该零点，使伸直时严格为 0。
    /// </summary>
    public double TiltZeroDeg { get; set; }

    /// <summary>v10：张开轴对应的重力倾斜零点（度）。</summary>
    public double SplayTiltZeroDeg { get; set; }

    /// <summary>
    /// 当前 Ref/Axis 所在坐标系对应的 yaw 偏置 ψ（度）。
    /// 运行时 ψ 由刚体同步转动在线估计并更新该值。
    /// </summary>
    public double YawBiasDeg { get; set; }

    /// <summary>
    /// 张开→握拳的旋转轴（在参考坐标系里），运行时把相对旋转投影到该轴取弯曲角。
    /// 借鉴 SlimeVR 的安装标定思路：不假设弯曲一定绕某个固定轴（X/Y/Z），
    /// 而是从校准时实际发生的旋转里学出来。全 0 表示旧版校准，退回欧拉 pitch。
    /// </summary>
    public double AxisX { get; set; }
    public double AxisY { get; set; }
    public double AxisZ { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasBendAxis => (AxisX * AxisX) + (AxisY * AxisY) + (AxisZ * AxisZ) > 1e-6;

    /// <summary>
    /// 五指张开方向的旋转轴（参考坐标系），用来把张开量投影成 splay。
    /// 全 0 表示没做过"五指张开"这一步，运行时退回旧的欧拉 yaw 算法。
    /// </summary>
    public double SplayAxisX { get; set; }
    public double SplayAxisY { get; set; }
    public double SplayAxisZ { get; set; }

    /// <summary>校准"五指张开"姿态时相对并拢姿态的角度（度），用于把 splay 归一化到 0..1。</summary>
    public double SplayDeg { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasSplayAxis => (SplayAxisX * SplayAxisX) + (SplayAxisY * SplayAxisY) + (SplayAxisZ * SplayAxisZ) > 1e-6;

    /// <summary>张开时相对参考姿态的 curl（度）。</summary>
    public double OpenDeg { get; set; }

    /// <summary>握拳时相对参考姿态的 curl（度）。</summary>
    public double FistDeg { get; set; } = 90.0;

    /// <summary>
    /// 每根手指独立的关节对齐旋转 joint_alignment。
    ///
    /// 借鉴「智能仿生手」方案：不再依赖单一的「手柄系 → 手背系」安装偏移，
    /// 而是给每根手指单独存一个 joint_alignment。运行时用
    ///   finger_aligned = conj(joint_alignment) ⊗ finger
    /// 把该指 IMU 先转到「以掌为参考的关节坐标系」，再和掌姿态比，
    /// 得到不受整体安装角影响的弯曲量。
    ///
    /// 全 0 表示未标定（等价于单位旋转），此时退回旧的 rel = conj(hand) ⊗ finger 路径，
    /// 保证 v6 老校准数据行为不变。
    /// </summary>
    public double JointAlignW { get; set; }
    public double JointAlignX { get; set; }
    public double JointAlignY { get; set; }
    public double JointAlignZ { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasJointAlignment =>
        Math.Abs(JointAlignW) > 1e-6
        || Math.Abs(JointAlignX) > 1e-6
        || Math.Abs(JointAlignY) > 1e-6
        || Math.Abs(JointAlignZ) > 1e-6;
}

/// <summary>一只手（左/右）的 IMU 校准结果。</summary>
public sealed class ImuHandCalibration
{
    /// <summary>
    /// 存档格式版本。
    /// 2：curl 用带符号 pitch + 弯曲轴投影。
    /// 3：修正 SignedAngleDegrees 的 w 符号归一化（旧版会把角度算成 360-θ），
    ///    并给 FistDeg 加了 20°~150° 的合理性钳制。
    /// 4：rel 的坐标系改为 conj(hand) ⊗ finger（手背坐标系为基准）。
    ///    旧版用 hand ⊗ conj(finger)，手掌一转弯曲量就漂 —— 旧数据必须重新校准。
    /// </summary>
    /// <summary>
    /// 6 = 支持用手柄姿态替代手背 IMU。
    ///     新增 ControllerMount* 字段：手柄坐标系 → 手背坐标系的固定旋转。
    ///     手柄绑在小臂末端（手腕外侧横放），与掌骨之间差一个固定安装角，
    ///     校准时一次性求出，运行时 hand = controllerRotation ⊗ mount。
    /// 7 = 每指独立关节对齐（joint_alignment）。
    ///     借鉴「智能仿生手」：给每根手指单独存一个 JointAlign*，
    ///     运行时 finger_aligned = conj(joint_alignment) ⊗ finger，
    ///     不再依赖单一安装偏移。v6 数据 JointAlign* 全 0，运行时退回旧路径。
    /// 8 = 每指保存 RefHand*（建立 Ref 时的手背原始姿态）+ YawBiasDeg（yaw 偏置补偿 ψ）。
    ///     6 轴 IMU 各自世界 yaw 基准不同，rel = conj(hand) ⊗ Rz(ψ) ⊗ finger。
    ///     v7 及更早数据没有 RefHand*，运行时暂不启用补偿（行为同旧版）。
    /// 10 = 不再用四元数相对姿态：每指保存手背系弯曲轴 GyroAxis* / 张开轴 GyroSplayAxis*，
    ///      运行时用「手指陀螺在映射轴上的投影 - 手背陀螺在轴上的投影」积分弯曲角，
    ///      用两颗加速度计重力方向的相对倾斜做绝对校正（TiltZeroDeg 为零点）。
    ///      v9 及更早数据没有 GyroAxis*，运行时回退旧算法，提示重新校准。
    /// </summary>
    public int Version { get; set; } = 10;

    public string Side { get; set; } = "right";
    public DateTime CalibratedUtc { get; set; } = DateTime.UtcNow;
    public List<ImuFingerCalibration> Fingers { get; set; } = new();

    // ── 手柄安装偏移（手柄坐标系 → 手背坐标系） ──
    // 手柄横绑在手腕外侧时，它的 +Z 大致指向手背法线方向的反面，
    // 需要一次固定旋转把两者对齐。全 0 表示没校准过，运行时退化为单位旋转。
    public double ControllerMountW { get; set; } = 1.0;
    public double ControllerMountX { get; set; }
    public double ControllerMountY { get; set; }
    public double ControllerMountZ { get; set; }

    /// <summary>手柄安装偏移是否有效（非单位四元数）。</summary>
    public bool HasControllerMount =>
        Math.Abs(ControllerMountW - 1.0) > 1e-4
        || Math.Abs(ControllerMountX) > 1e-4
        || Math.Abs(ControllerMountY) > 1e-4
        || Math.Abs(ControllerMountZ) > 1e-4;

    public ImuHandCalibration Clone() => new()
    {
        Version = Version,
        Side = Side,
        CalibratedUtc = CalibratedUtc,
        ControllerMountW = ControllerMountW,
        ControllerMountX = ControllerMountX,
        ControllerMountY = ControllerMountY,
        ControllerMountZ = ControllerMountZ,
        Fingers = Fingers.Select(f => new ImuFingerCalibration
        {
            Valid = f.Valid,
            RefW = f.RefW,
            RefX = f.RefX,
            RefY = f.RefY,
            RefZ = f.RefZ,
            RefHandW = f.RefHandW,
            RefHandX = f.RefHandX,
            RefHandY = f.RefHandY,
            RefHandZ = f.RefHandZ,
            MountW = f.MountW,
            MountX = f.MountX,
            MountY = f.MountY,
            MountZ = f.MountZ,
            GyroAxisX = f.GyroAxisX,
            GyroAxisY = f.GyroAxisY,
            GyroAxisZ = f.GyroAxisZ,
            GyroSplayAxisX = f.GyroSplayAxisX,
            GyroSplayAxisY = f.GyroSplayAxisY,
            GyroSplayAxisZ = f.GyroSplayAxisZ,
            TiltZeroDeg = f.TiltZeroDeg,
            SplayTiltZeroDeg = f.SplayTiltZeroDeg,
            YawBiasDeg = f.YawBiasDeg,
            AxisX = f.AxisX,
            AxisY = f.AxisY,
            AxisZ = f.AxisZ,
            SplayAxisX = f.SplayAxisX,
            SplayAxisY = f.SplayAxisY,
            SplayAxisZ = f.SplayAxisZ,
            SplayDeg = f.SplayDeg,
            OpenDeg = f.OpenDeg,
            FistDeg = f.FistDeg,
            JointAlignW = f.JointAlignW,
            JointAlignX = f.JointAlignX,
            JointAlignY = f.JointAlignY,
            JointAlignZ = f.JointAlignZ,
        }).ToList(),
    };
}

/// <summary>
/// IMU 三姿态校准（伸直 / 张开 / 握拳）的结果存档。
/// 只存在本机 %LOCALAPPDATA%\OpenFinger\imu_calibration.json。
/// </summary>
public static class ImuCalibrationStore
{
    private static readonly object Gate = new();

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OpenFinger",
        "imu_calibration.json");

    public static ImuHandCalibration? Load(string side)
    {
        try
        {
            lock (Gate)
            {
                if (!File.Exists(FilePath))
                {
                    return null;
                }

                var list = JsonSerializer.Deserialize<List<ImuHandCalibration>>(File.ReadAllText(FilePath));
                return list?.FirstOrDefault(item =>
                    string.Equals(item.Side, side, StringComparison.OrdinalIgnoreCase)
                    && item.Version >= 6
                    && item.Fingers.Count == 5);
            }
        }
        catch
        {
            return null;
        }
    }

    public static void Save(ImuHandCalibration calibration)
    {
        try
        {
            lock (Gate)
            {
                var directory = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var list = new List<ImuHandCalibration>();
                if (File.Exists(FilePath))
                {
                    try
                    {
                        list = JsonSerializer.Deserialize<List<ImuHandCalibration>>(File.ReadAllText(FilePath)) ?? new();
                    }
                    catch
                    {
                        list = new();
                    }
                }

                list.RemoveAll(item => string.Equals(item.Side, calibration.Side, StringComparison.OrdinalIgnoreCase));
                list.Add(calibration);
                File.WriteAllText(
                    FilePath,
                    JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }));
            }
        }
        catch
        {
            // 存档失败不影响运行
        }
    }

    public static void Clear(string side)
    {
        try
        {
            lock (Gate)
            {
                if (!File.Exists(FilePath))
                {
                    return;
                }

                var list = JsonSerializer.Deserialize<List<ImuHandCalibration>>(File.ReadAllText(FilePath)) ?? new();
                list.RemoveAll(item => string.Equals(item.Side, side, StringComparison.OrdinalIgnoreCase));
                File.WriteAllText(
                    FilePath,
                    JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }));
            }
        }
        catch
        {
        }
    }
}
