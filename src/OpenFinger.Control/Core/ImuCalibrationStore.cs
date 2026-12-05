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
    /// 5 = 修正四元数分量顺序（WPF 构造是 x,y,z,w）。
    /// 4 及更早的 Ref/Axis 是按错位约定算出来的，物理含义错误，必须作废重校。
    /// </summary>
    public int Version { get; set; } = 5;

    public string Side { get; set; } = "right";
    public DateTime CalibratedUtc { get; set; } = DateTime.UtcNow;
    public List<ImuFingerCalibration> Fingers { get; set; } = new();

    public ImuHandCalibration Clone() => new()
    {
        Version = Version,
        Side = Side,
        CalibratedUtc = CalibratedUtc,
        Fingers = Fingers.Select(f => new ImuFingerCalibration
        {
            Valid = f.Valid,
            RefW = f.RefW,
            RefX = f.RefX,
            RefY = f.RefY,
            RefZ = f.RefZ,
            AxisX = f.AxisX,
            AxisY = f.AxisY,
            AxisZ = f.AxisZ,
            SplayAxisX = f.SplayAxisX,
            SplayAxisY = f.SplayAxisY,
            SplayAxisZ = f.SplayAxisZ,
            SplayDeg = f.SplayDeg,
            OpenDeg = f.OpenDeg,
            FistDeg = f.FistDeg,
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
                    && item.Version >= 5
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
