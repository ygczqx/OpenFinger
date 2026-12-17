using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace OpenFinger.Control;

/// <summary>
/// OFQ 单颗 IMU 样本：姿态四元数（仅预览/旧路径兼容）+ 原始角速度（rad/s）与加速度向量（g）。
/// v10 起每颗 12 字段：ch,qw,qx,qy,qz,gx,gy,gz,amag,ax,ay,az；
/// 供「陀螺轴投影积分弯曲度 + 加速度重力倾斜度校正」使用。
/// </summary>
public readonly record struct ImuQuatSample(
    int Channel,
    double W,
    double X,
    double Y,
    double Z,
    double Gx,
    double Gy,
    double Gz,
    double Ax,
    double Ay,
    double Az,
    double AccMag,
    bool HasGyro,
    bool HasAcc);

public sealed class DiscoveryDevice
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = "OpenFinger";
    public string SerialPort { get; set; } = string.Empty;
    public string Mac { get; set; } = string.Empty;
    public string StaIp { get; set; } = string.Empty;
    public string Role { get; set; } = "unknown";
    public string State { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public int UdpPort { get; set; } = 39001;
    public int AdcMask { get; set; } = 31;
    public string BoardTarget { get; set; } = string.Empty;
    public string FirmwareVersion { get; set; } = string.Empty;
    public int ReportHz { get; set; }
    public int ThumbPin { get; set; } = -1;
    public int IndexPin { get; set; } = -1;
    public int MiddlePin { get; set; } = -1;
    public int RingPin { get; set; } = -1;
    public int PinkyPin { get; set; } = -1;
    public int JoystickVrxPin { get; set; } = -1;
    public int JoystickVryPin { get; set; } = -1;
    public int JoystickSwPin { get; set; } = -1;
    public bool BatteryAvailable { get; set; }
    public int BatteryPercent { get; set; } = -1;
    public int BatteryMillivolts { get; set; } = -1;
    public int ChipTempC { get; set; } = int.MinValue;
    public bool? PotOnly { get; set; }
    public int TrackingSwitchPin { get; set; } = -1;
    public string TrackingSwitchMode { get; set; } = "disabled";
    public int ButtonSystemPin { get; set; } = -1;
    public int ButtonAPin { get; set; } = -1;
    public int ButtonBPin { get; set; } = -1;
    public int BatteryAdcPin { get; set; } = -1;
    public int BatteryChargePin { get; set; } = -1;
    public int HapticPin { get; set; } = -1;
    public string ImuSdaList { get; set; } = "-1,-1,-1,-1,-1,-1";
    public string ImuSclList { get; set; } = "-1,-1,-1,-1,-1,-1";
    public bool BatteryChargingKnown { get; set; }
    public bool BatteryCharging { get; set; }
    public bool TrackingEnabled { get; set; } = true;
    public bool WifiConnected { get; set; }
    public bool WifiActive { get; set; }
    public bool UsbConnected { get; set; }
    public bool Online { get; set; }
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;
    public string Transport => WifiActive ? "Wi-Fi 实时" : WifiConnected ? "Wi-Fi" : UsbConnected ? "USB" : "离线";
    public bool UsbPreferred => UsbConnected && !WifiActive;
}

public sealed class UdpRuntimeMonitor : IDisposable
{
    private readonly UdpClient _udp;
    private readonly UdpClient? _forward;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _receiveLoop;
    private bool _disposed;

    public UdpRuntimeMonitor(int port, int forwardPort = 0)
    {
        Port = port;
        ForwardPort = forwardPort;
        _udp = new UdpClient(new IPEndPoint(IPAddress.Any, port));
        _forward = forwardPort > 0 ? new UdpClient() : null;
        _receiveLoop = Task.Run(ReceiveLoopAsync);
    }

    public int Port { get; }
    public int ForwardPort { get; }

    // 最后一个参数是物理按键位：bit0=系统键, bit1=A(左手 X), bit2=B(左手 Y)。
    public event Action<string, int[], int, bool?, int?, int?, bool?, int>? PacketReceived;
    public event Action<string, SerialStatusDto>? HeartbeatReceived;

    /// <summary>最近一条 OFHB 原文（调试用）。</summary>
    public static string LastHeartbeatRaw { get; private set; } = string.Empty;

    // IMU：来源 IP + 序号 + 毫秒 + ax,ay,az(mg) + gx,gy,gz(0.001°/s)
    public event Action<string, uint, uint, int, int, int, int, int, int>? ImuReceived;

    // 姿态四元数（及 v9 起附带的原始角速度/加速度幅值）：来源 IP + 序号 + 毫秒 + 整帧样本
    public event Action<string, uint, uint, System.Collections.Generic.IReadOnlyList<ImuQuatSample>>? QuatReceived;

    // IMU 帧统计：来源 IP + 本帧上报的传感器数量（0 表示固件在线但一颗都没探测到）
    public event Action<string, int>? QuatFrameReceived;

    private async Task ReceiveLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            UdpReceiveResult result;
            try
            {
                result = await _udp.ReceiveAsync(_cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch
            {
                if (_cts.IsCancellationRequested)
                {
                    break;
                }

                continue;
            }

            try
            {
                if (_forward is not null)
                {
                    await _forward.SendAsync(result.Buffer, result.Buffer.Length, new IPEndPoint(IPAddress.Loopback, ForwardPort)).ConfigureAwait(false);
                }
            }
            catch
            {
            }

            var sourceIp = result.RemoteEndPoint.Address.ToString();
            var text = Encoding.UTF8.GetString(result.Buffer).Trim();
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            if (TryParseAdcPacket(text, out var raws, out var mask, out var trackingEnabled, out var joystickRawX, out var joystickRawY, out var joystickPressed, out var buttonFlags))
            {
                PacketReceived?.Invoke(sourceIp, raws, mask, trackingEnabled, joystickRawX, joystickRawY, joystickPressed, buttonFlags);
                continue;
            }

            if (TryParseQuatFrameCount(text, out var sensorCount))
            {
                QuatFrameReceived?.Invoke(sourceIp, sensorCount);
            }

            if (TryParseQuatPackets(text, out var qSeq2, out var qMs2, out var quats) && quats.Count > 0)
            {
                QuatReceived?.Invoke(sourceIp, qSeq2, qMs2, quats);
                continue;
            }

            if (TryParseImuPacket(text, out var imuSeq, out var imuMs, out var ax, out var ay, out var az, out var gx, out var gy, out var gz))
            {
                ImuReceived?.Invoke(sourceIp, imuSeq, imuMs, ax, ay, az, gx, gy, gz);
                continue;
            }

            if (TryParseHeartbeatPacket(text, out var heartbeat))
            {
                LastHeartbeatRaw = text;
            HeartbeatReceived?.Invoke(sourceIp, heartbeat);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cts.Cancel();
        _udp.Dispose();
        _forward?.Dispose();
        _cts.Dispose();
        try
        {
            _receiveLoop.Wait(TimeSpan.FromMilliseconds(250));
        }
        catch
        {
        }
    }

    internal static bool TryParseAdcPacket(string text, out int[] raws, out int mask, out bool? trackingEnabled, out int? joystickRawX, out int? joystickRawY, out bool? joystickPressed, out int buttonFlags)
    {
        raws = [-1, -1, -1, -1, -1];
        mask = 0;
        trackingEnabled = null;
        joystickRawX = null;
        joystickRawY = null;
        joystickPressed = null;
        buttonFlags = 0;

        var line = text.Trim();
        if (!line.StartsWith("OFADC", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var parts = line.Split(',', StringSplitOptions.None);
        if (parts.Length < 9)
        {
            return false;
        }

        if (!int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out mask))
        {
            return false;
        }

        for (var index = 0; index < 5; index++)
        {
            raws[index] = ParseInt(parts, 4 + index, -1);
        }

        if (parts.Length > 9)
        {
            trackingEnabled = ParseBool(parts[9]);
        }

        if (parts.Length > 10)
        {
            var parsed = ParseNullableInt(parts[10]);
            joystickRawX = parsed >= 0 ? parsed : null;
        }

        if (parts.Length > 11)
        {
            var parsed = ParseNullableInt(parts[11]);
            joystickRawY = parsed >= 0 ? parsed : null;
        }

        if (parts.Length > 13)
        {
            buttonFlags = ParseInt(parts, 13, 0);
        }

        if (parts.Length > 12)
        {
            joystickPressed = ParseBool(parts[12]);
        }

        return true;
    }

    /// <summary>
    /// 解析 OFQ 里的所有 IMU 条目。
    /// v10：OFQ,seq,ms,n, ch,qw,qx,qy,qz,gx,gy,gz,amag,ax,ay,az, ch,...（每颗 12 字段）
    /// v9 ：OFQ,seq,ms,n, ch,qw,qx,qy,qz,gx,gy,gz,amag, ch,...（每颗 9 字段）
    /// 旧固件：OFQ,seq,ms,n, ch,qw,qx,qy,qz, ch,...（每颗 5 字段，没有角速度/加速度）
    /// </summary>
    private static bool TryParseQuatPackets(
        string text,
        out uint seq,
        out uint millis,
        out System.Collections.Generic.List<ImuQuatSample> quats)
    {
        seq = 0;
        millis = 0;
        quats = new System.Collections.Generic.List<ImuQuatSample>();

        var line = text.Trim();
        if (!line.StartsWith("OFQ,", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var parts = line.Split(',', StringSplitOptions.None);
        if (parts.Length < 4)
        {
            return false;
        }

        uint.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out seq);
        uint.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out millis);
        int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var declaredCount);

        // 按头部声明的传感器数判定每颗字段数：12（v10）/ 9（v9）/ 5（旧）。
        // 仅看总长度会误判：12*k 和 9*k 在部分 k 上相等（如 36、72），
        // 所以必须和头部 n 一起核对。
        var payloadFields = parts.Length - 4;
        var fieldsPerItem = 0;
        if (declaredCount > 0 && payloadFields == 12 * declaredCount)
        {
            fieldsPerItem = 12;
        }
        else if (declaredCount > 0 && payloadFields == 9 * declaredCount)
        {
            fieldsPerItem = 9;
        }
        else if (declaredCount > 0 && payloadFields == 5 * declaredCount)
        {
            fieldsPerItem = 5;
        }
        else if (payloadFields >= 12 && payloadFields % 12 == 0)
        {
            fieldsPerItem = 12;
        }
        else if (payloadFields >= 9 && payloadFields % 9 == 0)
        {
            fieldsPerItem = 9;
        }
        else
        {
            fieldsPerItem = 5;
        }

        for (var index = 4; index + fieldsPerItem - 1 < parts.Length; index += fieldsPerItem)
        {
            if (!int.TryParse(parts[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out var channel))
            {
                break;
            }

            if (!double.TryParse(parts[index + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var w) ||
                !double.TryParse(parts[index + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ||
                !double.TryParse(parts[index + 3], NumberStyles.Float, CultureInfo.InvariantCulture, out var y) ||
                !double.TryParse(parts[index + 4], NumberStyles.Float, CultureInfo.InvariantCulture, out var z))
            {
                break;
            }

            var gx = 0.0;
            var gy = 0.0;
            var gz = 0.0;
            var ax = 0.0;
            var ay = 0.0;
            var az = 0.0;
            var accMag = 0.0;
            var hasGyro = false;
            var hasAcc = false;
            if (fieldsPerItem >= 9
                && double.TryParse(parts[index + 5], NumberStyles.Float, CultureInfo.InvariantCulture, out gx)
                && double.TryParse(parts[index + 6], NumberStyles.Float, CultureInfo.InvariantCulture, out gy)
                && double.TryParse(parts[index + 7], NumberStyles.Float, CultureInfo.InvariantCulture, out gz)
                && double.TryParse(parts[index + 8], NumberStyles.Float, CultureInfo.InvariantCulture, out accMag))
            {
                // amag=0 是固件本帧采样失败时发的占位值，不能拿来积分。
                hasGyro = double.IsFinite(gx) && double.IsFinite(gy) && double.IsFinite(gz)
                          && double.IsFinite(accMag) && accMag > 0.2;

                if (fieldsPerItem == 12
                    && double.TryParse(parts[index + 9], NumberStyles.Float, CultureInfo.InvariantCulture, out ax)
                    && double.TryParse(parts[index + 10], NumberStyles.Float, CultureInfo.InvariantCulture, out ay)
                    && double.TryParse(parts[index + 11], NumberStyles.Float, CultureInfo.InvariantCulture, out az))
                {
                    hasAcc = hasGyro
                             && double.IsFinite(ax) && double.IsFinite(ay) && double.IsFinite(az)
                             && (ax * ax + ay * ay + az * az) > 0.04;
                }
                else
                {
                    ax = ay = az = 0.0;
                }

                if (fieldsPerItem == 9)
                {
                    // v9 只有加速度幅值，没有向量，不能用于重力倾斜计算。
                    accMag = double.IsFinite(accMag) ? accMag : 0.0;
                }
            }

            quats.Add(new ImuQuatSample(channel, w, x, y, z, gx, gy, gz, ax, ay, az, accMag, hasGyro, hasAcc));
        }

        return true;
    }

    private static bool TryParseQuatFrameCount(string text, out int sensorCount)
    {
        sensorCount = 0;
        var line = text.Trim();
        if (!line.StartsWith("OFQ,", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var parts = line.Split(',', StringSplitOptions.None);
        if (parts.Length < 4)
        {
            return false;
        }

        return int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out sensorCount);
    }

    private static bool TryParseQuatPacket(
        string text,
        out uint seq,
        out uint millis,
        out int channel,
        out double qw,
        out double qx,
        out double qy,
        out double qz)
    {
        seq = 0;
        millis = 0;
        channel = 0;
        qw = 1;
        qx = qy = qz = 0;

        var line = text.Trim();
        if (!line.StartsWith("OFQ,", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // OFQ,seq,ms,n, ch,qw,qx,qy,qz, [...]
        var parts = line.Split(',', StringSplitOptions.None);
        if (parts.Length < 9)
        {
            return false;
        }

        uint.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out seq);
        uint.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out millis);
        channel = ParseInt(parts, 4, 0);

        if (!double.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out qw) ||
            !double.TryParse(parts[6], NumberStyles.Float, CultureInfo.InvariantCulture, out qx) ||
            !double.TryParse(parts[7], NumberStyles.Float, CultureInfo.InvariantCulture, out qy) ||
            !double.TryParse(parts[8], NumberStyles.Float, CultureInfo.InvariantCulture, out qz))
        {
            return false;
        }

        return true;
    }

    private static bool TryParseImuPacket(
        string text,
        out uint seq,
        out uint millis,
        out int ax,
        out int ay,
        out int az,
        out int gx,
        out int gy,
        out int gz)
    {
        seq = 0;
        millis = 0;
        ax = ay = az = gx = gy = gz = 0;

        var line = text.Trim();
        if (!line.StartsWith("OFIMU,", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var parts = line.Split(',', StringSplitOptions.None);
        if (parts.Length < 9)
        {
            return false;
        }

        if (!uint.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out seq))
        {
            return false;
        }

        uint.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out millis);

        ax = ParseInt(parts, 3, 0);
        ay = ParseInt(parts, 4, 0);
        az = ParseInt(parts, 5, 0);
        gx = ParseInt(parts, 6, 0);
        gy = ParseInt(parts, 7, 0);
        gz = ParseInt(parts, 8, 0);
        return true;
    }

    private static bool TryParseHeartbeatPacket(string text, out SerialStatusDto status)
    {
        status = new SerialStatusDto();
        var line = text.Trim();
        if (!line.StartsWith("OFHB ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            var json = line[5..].Trim();
            var root = JsonNode.Parse(json)?.AsObject();
            if (root is null)
            {
                return false;
            }

            status = ParseStatus(root);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static SerialStatusDto ParseStatus(JsonObject root)
    {
        return new SerialStatusDto
        {
            Device = GetString(root, "device"),
            State = GetString(root, "state"),
            Message = GetString(root, "message"),
            Mac = GetString(root, "mac"),
            StaIp = GetString(root, "sta_ip"),
            WifiConnected = GetBool(root, "wifi_connected"),
            HostIp = GetString(root, "host_ip"),
            UdpPort = GetInt(root, "udp_port", 39001),
            AdcMask = GetInt(root, "adc_mask", 31),
            AdcStreaming = GetBool(root, "adc_streaming"),
            Role = GetString(root, "role"),
            TrackingEnabled = GetBool(root, "tracking_enabled"),
            BoardTarget = GetString(root, "board_target"),
            FirmwareVersion = GetString(root, "firmware_version"),
            ReportHz = GetInt(root, "report_hz", 0),
            ThumbPin = GetInt(root, "thumb_pin", -1),
            IndexPin = GetInt(root, "index_pin", -1),
            MiddlePin = GetInt(root, "middle_pin", -1),
            RingPin = GetInt(root, "ring_pin", -1),
            PinkyPin = GetInt(root, "pinky_pin", -1),
            JoystickVrxPin = GetInt(root, "joystick_vrx_pin", -1),
            JoystickVryPin = GetInt(root, "joystick_vry_pin", -1),
            JoystickSwPin = GetInt(root, "joystick_sw_pin", -1),
            BatteryAdcPin = GetInt(root, "battery_adc_pin", -1),
            BatteryChargePin = GetInt(root, "battery_charge_pin", -1),
            HapticPin = GetInt(root, "haptic_pin", -1),
            ButtonSystemPin = GetInt(root, "button_system_pin", -1),
            ButtonAPin = GetInt(root, "button_a_pin", -1),
            ButtonBPin = GetInt(root, "button_b_pin", -1),
            TrackingSwitchPin = GetInt(root, "tracking_switch_pin", -1),
            TrackingSwitchMode = GetString(root, "tracking_switch_mode"),
            ImuSdaList = GetString(root, "imu_sda"),
            ImuSclList = GetString(root, "imu_scl"),
            PotOnly = GetBool(root, "pot_only"),
            ImuOnly = GetBool(root, "imu_only"),
            BatteryAvailable = GetBool(root, "battery_available") ?? false,
            BatteryMillivolts = GetInt(root, "battery_mv", -1),
            ChipTempC = GetInt(root, "chip_temp_c", int.MinValue),
            BatteryPercent = GetInt(root, "battery_percent", -1),
            BatteryChargingKnown = GetBool(root, "battery_charging_known") ?? false,
            BatteryCharging = GetBool(root, "battery_charging") ?? false,
            ProtocolVersion = GetString(root, "protocol_version"),
            Capabilities = GetString(root, "capabilities")
        };
    }

    private static string? GetString(JsonObject root, string name)
    {
        // 同一字段在不同固件里类型不同（例如 imu_sda 在 POT 固件是数字、在 IMU 固件是 "6,11,..." 字符串），
        // 所以统一按文本取值，不要直接 GetValue<string>()（数字会抛异常）。
        if (!root.TryGetPropertyValue(name, out var node) || node is null)
        {
            return null;
        }

        return node is JsonValue value && value.TryGetValue<string>(out var text) ? text : node.ToString();
    }
    private static int GetInt(JsonObject root, string name, int fallback) => root.TryGetPropertyValue(name, out var node) && node is not null && int.TryParse(node.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;
    private static bool? GetBool(JsonObject root, string name) => root.TryGetPropertyValue(name, out var node) ? ParseBool(node?.ToString()) : null;
    private static bool? ParseBool(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var text = value.Trim();
        if (string.Equals(text, "1", StringComparison.OrdinalIgnoreCase) || string.Equals(text, "true", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(text, "0", StringComparison.OrdinalIgnoreCase) || string.Equals(text, "false", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return null;
    }

    private static int ParseInt(string[] parts, int index, int fallback)
    {
        if (index >= parts.Length)
        {
            return fallback;
        }

        return int.TryParse(parts[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;
    }

    private static int ParseNullableInt(string value)
    {
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : -1;
    }
}

public sealed class RuntimeFramePublisher : IDisposable
{
    private sealed class HandState
    {
        public bool Present { get; set; }
        public bool Stale { get; set; }
        public double[] Bends { get; } = new double[5];
        public double[] Splays { get; } = new double[5];   // -1..1，无数据时全 0
        public bool JoystickAvailable { get; set; }
        public double JoystickX { get; set; }
        public double JoystickY { get; set; }
        public bool JoystickPressed { get; set; }
        public bool JoystickTouched { get; set; }
        public int JoystickAxisMode { get; set; }
        public int JoystickClickAction { get; set; }
        public bool TriggerClick { get; set; }
        public bool GripClick { get; set; }
        public bool PrimaryClick { get; set; }
        public bool SecondaryClick { get; set; }
        public bool SystemClick { get; set; }
        public ControllerPoseOffsetConfig PoseOffset { get; set; } = new();
    }

    private readonly object _lock = new();
    private bool _suspendPublish;
    private readonly UdpClient _udp = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly HandState _left = new();
    private readonly HandState _right = new();
    private ulong _seq;
    private bool _disposed;

    public RuntimeFramePublisher(int port)
    {
        Port = port;
    }

    public int Port { get; private set; }

    public void UpdatePort(int port)
    {
        lock (_lock)
        {
            Port = port;
        }
    }

    public void UpdateHand(string side, bool present, bool stale, IReadOnlyList<double> bends, IReadOnlyList<double>? splays = null)
    {
        lock (_lock)
        {
            var target = SelectHand(side);
            target.Present = present;
            target.Stale = stale;
            for (var i = 0; i < target.Bends.Length; i++)
            {
                target.Bends[i] = i < bends.Count ? bends[i] : 0.0;
            }

            if (splays is not null)
            {
                for (var i = 0; i < target.Splays.Length; i++)
                {
                    target.Splays[i] = i < splays.Count ? splays[i] : 0.0;
                }
            }

            PublishLocked();
        }
    }

    public void UpdateJoystick(string side, bool available, double axisX, double axisY, bool pressed, bool touched, int axisMode, int clickAction)
    {
        lock (_lock)
        {
            var target = SelectHand(side);
            target.JoystickAvailable = available;
            target.JoystickX = axisX;
            target.JoystickY = axisY;
            target.JoystickPressed = pressed;
            target.JoystickTouched = touched;
            target.JoystickAxisMode = axisMode;
            target.JoystickClickAction = clickAction;
            PublishLocked();
        }
    }

    public void UpdatePoseOffset(string side, ControllerPoseOffsetConfig offset)
    {
        lock (_lock)
        {
            var target = SelectHand(side);
            target.PoseOffset = ClonePoseOffset(offset);
            PublishLocked();
        }
    }

    public void UpdateVirtualButtons(string side, bool triggerClick, bool gripClick, bool primaryClick, bool secondaryClick, bool systemClick)
    {
        lock (_lock)
        {
            var target = SelectHand(side);
            target.TriggerClick = triggerClick;
            target.GripClick = gripClick;
            target.PrimaryClick = primaryClick;
            target.SecondaryClick = secondaryClick;
            target.SystemClick = systemClick;
            PublishLocked();
        }
    }

    private HandState SelectHand(string side)
    {
        return string.Equals(side, "left", StringComparison.OrdinalIgnoreCase) ? _left : _right;
    }

    /// <summary>批量更新：Begin 之后所有 Update* 都不发包，End 时发一次。</summary>
    public void BeginBatch()
    {
        lock (_lock)
        {
            _suspendPublish = true;
        }
    }

    public void EndBatch()
    {
        lock (_lock)
        {
            _suspendPublish = false;
            PublishLocked();
        }
    }

    private void PublishLocked()
    {
        if (_suspendPublish)
        {
            return;
        }

        if (_disposed || Port <= 0)
        {
            return;
        }

        var text = Serialize();
        var bytes = Encoding.UTF8.GetBytes(text);
        try
        {
            _udp.Send(bytes, bytes.Length, new IPEndPoint(IPAddress.Loopback, Port));
        }
        catch
        {
        }
    }

    private string Serialize()
    {
        var left = _left;
        var right = _right;
        var parts = new List<string>(43)
        {
            "OFRUNTIME",
            (++_seq).ToString(CultureInfo.InvariantCulture),
            ((ulong)_clock.ElapsedMilliseconds).ToString(CultureInfo.InvariantCulture),
            Bool01(left.Present),
            Bool01(left.Stale)
        };

        AppendFingerBends(parts, left.Bends);
        AppendJoystick(parts, left);
        AppendVirtualButtons(parts, left);
        parts.Add(Bool01(right.Present));
        parts.Add(Bool01(right.Stale));
        AppendFingerBends(parts, right.Bends);
        AppendJoystick(parts, right);
        AppendVirtualButtons(parts, right);
        if (HasPoseOffset(left.PoseOffset) || HasPoseOffset(right.PoseOffset))
        {
            AppendPoseOffset(parts, left.PoseOffset);
            AppendPoseOffset(parts, right.PoseOffset);
        }

        // 张开（splay）：有非零值才追加，保持旧格式兼容
        if (HasSplay(left.Splays) || HasSplay(right.Splays))
        {
            parts.Add("S");
            AppendSplays(parts, left.Splays);
            AppendSplays(parts, right.Splays);
        }

        return string.Join(',', parts);
    }

    private static bool HasSplay(IReadOnlyList<double> splays)
    {
        for (var i = 0; i < splays.Count; i++)
        {
            if (Math.Abs(splays[i]) > 1e-6)
            {
                return true;
            }
        }

        return false;
    }

    private static void AppendSplays(List<string> parts, IReadOnlyList<double> splays)
    {
        for (var i = 0; i < 5; i++)
        {
            var value = i < splays.Count ? splays[i] : 0.0;
            parts.Add(value.ToString("0.0000", CultureInfo.InvariantCulture));
        }
    }

    private static void AppendFingerBends(List<string> parts, IReadOnlyList<double> bends)
    {
        for (var i = 0; i < 5; i++)
        {
            var bend = i < bends.Count ? bends[i] : 0.0;
            parts.Add(bend.ToString("0.0000", CultureInfo.InvariantCulture));
        }
    }

    private static void AppendJoystick(List<string> parts, HandState hand)
    {
        parts.Add(Bool01(hand.JoystickAvailable));
        parts.Add(hand.JoystickX.ToString("0.0000", CultureInfo.InvariantCulture));
        parts.Add(hand.JoystickY.ToString("0.0000", CultureInfo.InvariantCulture));
        parts.Add(Bool01(hand.JoystickPressed));
        parts.Add(Bool01(hand.JoystickTouched));
        parts.Add(hand.JoystickAxisMode.ToString(CultureInfo.InvariantCulture));
        parts.Add(hand.JoystickClickAction.ToString(CultureInfo.InvariantCulture));
    }

    private static void AppendVirtualButtons(List<string> parts, HandState hand)
    {
        parts.Add(Bool01(hand.TriggerClick));
        parts.Add(Bool01(hand.GripClick));
        parts.Add(Bool01(hand.PrimaryClick));
        parts.Add(Bool01(hand.SecondaryClick));
        parts.Add(Bool01(hand.SystemClick));
    }

    private static bool HasPoseOffset(ControllerPoseOffsetConfig offset)
    {
        return Math.Abs(offset.PositionX) > 0.00001
            || Math.Abs(offset.PositionY) > 0.00001
            || Math.Abs(offset.PositionZ) > 0.00001
            || Math.Abs(offset.RotationPitch) > 0.00001
            || Math.Abs(offset.RotationYaw) > 0.00001
            || Math.Abs(offset.RotationRoll) > 0.00001;
    }

    private static void AppendPoseOffset(List<string> parts, ControllerPoseOffsetConfig offset)
    {
        parts.Add(offset.PositionX.ToString("0.0000", CultureInfo.InvariantCulture));
        parts.Add(offset.PositionY.ToString("0.0000", CultureInfo.InvariantCulture));
        parts.Add(offset.PositionZ.ToString("0.0000", CultureInfo.InvariantCulture));
        parts.Add(offset.RotationPitch.ToString("0.0000", CultureInfo.InvariantCulture));
        parts.Add(offset.RotationYaw.ToString("0.0000", CultureInfo.InvariantCulture));
        parts.Add(offset.RotationRoll.ToString("0.0000", CultureInfo.InvariantCulture));
    }

    private static ControllerPoseOffsetConfig ClonePoseOffset(ControllerPoseOffsetConfig offset) => new()
    {
        PositionX = Math.Clamp(double.IsFinite(offset.PositionX) ? offset.PositionX : 0.0, -1.0, 1.0),
        PositionY = Math.Clamp(double.IsFinite(offset.PositionY) ? offset.PositionY : 0.0, -1.0, 1.0),
        PositionZ = Math.Clamp(double.IsFinite(offset.PositionZ) ? offset.PositionZ : 0.0, -1.0, 1.0),
        RotationPitch = Math.Clamp(double.IsFinite(offset.RotationPitch) ? offset.RotationPitch : 0.0, -180.0, 180.0),
        RotationYaw = Math.Clamp(double.IsFinite(offset.RotationYaw) ? offset.RotationYaw : 0.0, -180.0, 180.0),
        RotationRoll = Math.Clamp(double.IsFinite(offset.RotationRoll) ? offset.RotationRoll : 0.0, -180.0, 180.0)
    };

    private static string Bool01(bool value) => value ? "1" : "0";

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _udp.Dispose();
    }
}
