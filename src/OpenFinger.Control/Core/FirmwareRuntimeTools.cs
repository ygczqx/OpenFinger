using System.IO;
using System.IO.Ports;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace OpenFinger.Control;

public sealed class FirmwareTools
{
    public string RepositoryRoot { get; }

    public FirmwareTools(string repositoryRoot)
    {
        RepositoryRoot = repositoryRoot;
    }

    public static string ResolveRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var isSourceTree = File.Exists(Path.Combine(dir.FullName, "CMakeLists.txt"))
                && Directory.Exists(Path.Combine(dir.FullName, "src", "firmware"))
                && Directory.Exists(Path.Combine(dir.FullName, "src", "drivers"));

            var isPackageTree = File.Exists(Path.Combine(dir.FullName, "VERSION"))
                && Directory.Exists(Path.Combine(dir.FullName, "drivers", "openfinger"));

            // 便携版/安装器把驱动放在 Driver/ 下，且包根不带 VERSION
            var isDriverBundleTree = File.Exists(Path.Combine(dir.FullName, "Driver", "driver.vrdrivermanifest"));

            if (isSourceTree || isPackageTree || isDriverBundleTree)
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }

        return Directory.GetCurrentDirectory();
    }

    public static IReadOnlyList<string> EnumeratePorts()
    {
        try
        {
            return SerialPort.GetPortNames().OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }
}

public sealed class SerialStatusDto
{
    public string? Device { get; set; }
    public string? State { get; set; }
    public string? Message { get; set; }
    public string? Mac { get; set; }
    public string? StaIp { get; set; }
    public bool? WifiConnected { get; set; }
    public string? HostIp { get; set; }
    public int UdpPort { get; set; } = 39001;
    public int AdcMask { get; set; } = 31;
    public bool? AdcStreaming { get; set; }
    public string? Role { get; set; }
    public bool? TrackingEnabled { get; set; }
    public string? BoardTarget { get; set; }
    public string? FirmwareVersion { get; set; }
    public int ReportHz { get; set; }
    public int ThumbPin { get; set; } = -1;
    public int IndexPin { get; set; } = -1;
    public int MiddlePin { get; set; } = -1;
    public int RingPin { get; set; } = -1;
    public int PinkyPin { get; set; } = -1;
    public int JoystickVrxPin { get; set; } = -1;
    public int JoystickVryPin { get; set; } = -1;
    public int JoystickSwPin { get; set; } = -1;
    public int BatteryAdcPin { get; set; } = -1;
    public int BatteryChargePin { get; set; } = -1;
    public int HapticPin { get; set; } = -1;
    public int ButtonSystemPin { get; set; } = -1;
    public int ButtonAPin { get; set; } = -1;
    public int ButtonBPin { get; set; } = -1;
    public int TrackingSwitchPin { get; set; } = -1;
    public string? TrackingSwitchMode { get; set; }
    public string? ImuSdaList { get; set; }
    public string? ImuSclList { get; set; }
    /// <summary>6 颗 IMU 各自的轴向映射（"x,y,z|-x,y,z|..."）；单份时由调用方按 6 颗统一处理。</summary>
    public string? ImuMapList { get; set; }
    /// <summary>IMU 固件实际使用的采样/上报频率（imu_hz）。POT 固件也有这个字段但通常是默认值。</summary>
    public int ImuHz { get; set; }
    public bool? PotOnly { get; set; }
    public bool? ImuOnly { get; set; }
    public int HapticDuty { get; set; } = -1;
    public int HapticPulseMs { get; set; } = -1;
    public bool BatteryAvailable { get; set; }
    public int BatteryMillivolts { get; set; } = -1;
    public int ChipTempC { get; set; } = int.MinValue;
    public int BatteryPercent { get; set; } = -1;
    public bool BatteryChargingKnown { get; set; }
    public bool BatteryCharging { get; set; }
    public string? ProtocolVersion { get; set; }
    public string? Capabilities { get; set; }
}

public static class OpenFingerWire
{
    public static string BuildProvisionCommand(string ssid, string password, string hostIp, int udpPort, int adcMask, string role)
    {
        var fields = new Dictionary<string, string>
        {
            ["ssid"] = ssid,
            ["password"] = password,
            ["save"] = "1",
            ["host_ip"] = hostIp,
            ["udp_port"] = udpPort.ToString(),
            ["adc_mask"] = adcMask.ToString(),
            ["role"] = role
        };
        return "OFPROV " + BuildQuery(fields);
    }

    public static string BuildRoleCommand(string role)
    {
        return "OFADC_CFG " + BuildQuery(new Dictionary<string, string> { ["role"] = role });
    }

    public static string BuildRuntimeConfigCommand(FirmwareConfig firmwareConfig, string? role, string hostIp, int udpPort)
    {
        return BuildRuntimeConfigCommand(
            hostIp,
            udpPort,
            31,
            string.IsNullOrWhiteSpace(role) ? "unknown" : role,
            firmwareConfig.ReportRateHz,
            firmwareConfig.ThumbPin,
            firmwareConfig.IndexPin,
            firmwareConfig.MiddlePin,
            firmwareConfig.RingPin,
            firmwareConfig.PinkyPin,
            firmwareConfig.TrackingSwitchPin,
            firmwareConfig.TrackingSwitchMode,
            firmwareConfig.JoystickVrxPin,
            firmwareConfig.JoystickVryPin,
            firmwareConfig.JoystickSwPin,
            firmwareConfig.BatteryAdcPin,
            firmwareConfig.BatteryChargePin,
            firmwareConfig.ButtonSystemPin,
            firmwareConfig.ButtonAPin,
            firmwareConfig.ButtonBPin,
            firmwareConfig.HapticPin,
            firmwareConfig.HapticDuty,
            firmwareConfig.HapticPulseMs);
    }

    public static string BuildRuntimeConfigCommand(
        string hostIp,
        int udpPort,
        int adcMask,
        string role,
        int reportHz,
        int thumbPin,
        int indexPin,
        int middlePin,
        int ringPin,
        int pinkyPin,
        int trackingSwitchPin,
        string trackingSwitchMode,
        int joystickVrxPin,
        int joystickVryPin,
        int joystickSwPin,
        int batteryAdcPin,
        int batteryChargePin,
        int buttonSystemPin,
        int buttonAPin,
        int buttonBPin,
        int hapticPin,
        int hapticDuty,
        int hapticPulseMs)
    {
        return "OFADC_CFG " + BuildQuery(new Dictionary<string, string>
        {
            ["host_ip"] = hostIp,
            ["udp_port"] = udpPort.ToString(),
            ["adc_mask"] = adcMask.ToString(),
            ["role"] = role,
            ["report_hz"] = reportHz.ToString(),
            ["thumb_pin"] = thumbPin.ToString(),
            ["index_pin"] = indexPin.ToString(),
            ["middle_pin"] = middlePin.ToString(),
            ["ring_pin"] = ringPin.ToString(),
            ["pinky_pin"] = pinkyPin.ToString(),
            ["tracking_switch_pin"] = trackingSwitchPin.ToString(),
            ["tracking_switch_mode"] = trackingSwitchMode,
            ["joystick_vrx_pin"] = joystickVrxPin.ToString(),
            ["joystick_vry_pin"] = joystickVryPin.ToString(),
            ["joystick_sw_pin"] = joystickSwPin.ToString(),
            ["battery_adc_pin"] = batteryAdcPin.ToString(),
            ["battery_charge_pin"] = batteryChargePin.ToString(),
            ["button_system_pin"] = buttonSystemPin.ToString(),
            ["button_a_pin"] = buttonAPin.ToString(),
            ["button_b_pin"] = buttonBPin.ToString(),
            ["haptic_pin"] = hapticPin.ToString(),
            ["haptic_duty"] = hapticDuty.ToString(),
            ["haptic_pulse_ms"] = hapticPulseMs.ToString()
        });
    }

    public static async Task SendSerialCommandAsync(string portName, string command, int timeoutMs = 3500)
    {
        await Task.Run(() =>
        {
            using var port = CreatePort(portName, timeoutMs);
            port.Open();

            // ESP32-S3 原生 USB-CDC 的接收缓冲很小：一次 WriteLine 写入三四百字节会被截断，
            // 固件收到残缺命令（表现为"命令发出去了，但引脚配置不生效、也不回状态"）。
            // 分块写入，每块 Flush + 短暂等待，让固件来得及把数据读走。
            const int chunkSize = 48;
            for (var offset = 0; offset < command.Length; offset += chunkSize)
            {
                var length = Math.Min(chunkSize, command.Length - offset);
                port.Write(command.Substring(offset, length));
                port.BaseStream.Flush();
                Thread.Sleep(30);
            }

            port.Write("\r\n");
            port.BaseStream.Flush();
            Thread.Sleep(60);
        });
    }

    public static async Task<SerialStatusDto> QuerySerialStatusAsync(string portName, int timeoutMs = 4500)
    {
        return await Task.Run(() =>
        {
            using var port = CreatePort(portName, timeoutMs);
            port.Open();
            port.WriteLine("OFSTATUS");
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                string line;
                try
                {
                    line = port.ReadLine().Trim();
                }
                catch (TimeoutException)
                {
                    continue;
                }

                // 允许 OFSTATUS 出现在行中间（数据帧可能和回复粘在同一行）
                var statusIndex = line.IndexOf("OFSTATUS", StringComparison.OrdinalIgnoreCase);
                if (statusIndex < 0)
                {
                    continue;
                }

                // 打开串口时 DTR/RTS 会让芯片复位。复位窗口内发出的第一条命令可能被回显一次，
                // 于是收到的是 "OFSTATUS OFSTATUS {json}"；ESP-ROM 横幅之类的噪声也可能并进同一行。
                // JSON 负载一定从第一个 '{' 开始，因此不要按固定长度切前缀。
                var payloadStart = line.IndexOf('{', statusIndex);
                if (payloadStart < 0)
                {
                    continue;
                }

                return ParseStatusJson(line[payloadStart..]);
            }

            throw new InvalidOperationException("device did not answer OFSTATUS");
        });
    }

    public static string ResolveHostIp(string configuredHostIp, string? deviceIp)
    {
        if (!string.IsNullOrWhiteSpace(configuredHostIp)
            && !string.Equals(configuredHostIp, "auto", StringComparison.OrdinalIgnoreCase))
        {
            return configuredHostIp;
        }

        // 固件的 parseHostIp 明确拒绝空值和字符串 "auto"，所以解析不出本机地址时
        // 返回空串，由调用方给出明确错误，而不是把一个必然被固件拒绝的值发下去。
        return ResolveLocalIpv4Near(deviceIp);
    }

    public static bool IsLocalHostIp(string? value)
    {
        if (!IPAddress.TryParse(value, out var address))
        {
            return false;
        }

        return NetworkInterface.GetAllNetworkInterfaces()
            .SelectMany(item => item.GetIPProperties().UnicastAddresses)
            .Any(item => item.Address.AddressFamily == AddressFamily.InterNetwork && item.Address.Equals(address));
    }

    public static bool IsDeprioritizedLocalIp(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            || value.StartsWith("127.", StringComparison.Ordinal)
            || value.StartsWith("169.254.", StringComparison.Ordinal)
            || value == "0.0.0.0";
    }

    private static SerialPort CreatePort(string portName, int timeoutMs) => new(portName, 115200)
    {
        NewLine = "\n",
        ReadTimeout = Math.Max(250, timeoutMs / 4),
        WriteTimeout = timeoutMs,
        // 不要断言 DTR/RTS。ESP32-S3 的原生 USB Serial/JTAG 会因此进入 ROM 下载模式，
        // 应用会停止运行：串口不再应答、Wi-Fi 断开、UDP 也不再推流，界面上表现为
        // "设备一直连着但没有任何输入"。轮询状态和下发命令都不需要动这两根线。
        DtrEnable = false,
        RtsEnable = false,
        Encoding = Encoding.ASCII
    };

    private static SerialStatusDto ParseStatusJson(string json)
    {
        var root = JsonNode.Parse(json)?.AsObject() ?? throw new InvalidOperationException("invalid OFSTATUS json");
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
            ImuMapList = GetString(root, "imu_map_list") ?? GetString(root, "imu_map"),
            ImuHz = GetInt(root, "imu_hz", 0),
            PotOnly = GetBool(root, "pot_only"),
            ImuOnly = GetBool(root, "imu_only"),
            HapticDuty = GetInt(root, "haptic_duty", -1),
            HapticPulseMs = GetInt(root, "haptic_pulse_ms", -1),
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

    private static string BuildQuery(IReadOnlyDictionary<string, string> fields)
    {
        return string.Join("&", fields.Select(item => $"{Uri.EscapeDataString(item.Key)}={Uri.EscapeDataString(item.Value ?? string.Empty)}"));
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
    private static int GetInt(JsonObject root, string name, int fallback) => root.TryGetPropertyValue(name, out var node) && node is not null && int.TryParse(node.ToString(), out var value) ? value : fallback;
    private static bool? GetBool(JsonObject root, string name) => root.TryGetPropertyValue(name, out var node) && node is not null && bool.TryParse(node.ToString(), out var value) ? value : null;

    private static string ResolveLocalIpv4Near(string? deviceIp)
    {
        var candidates = NetworkInterface.GetAllNetworkInterfaces()
            .Where(item => item.OperationalStatus == OperationalStatus.Up)
            .SelectMany(item => item.GetIPProperties().UnicastAddresses)
            .Where(item => item.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(item => item.Address.ToString())
            .Where(item => !IsDeprioritizedLocalIp(item))
            .ToList();

        if (IPAddress.TryParse(deviceIp, out var remote))
        {
            var remoteBytes = remote.GetAddressBytes();
            var sameSubnet = candidates.FirstOrDefault(candidate =>
            {
                var localBytes = IPAddress.Parse(candidate).GetAddressBytes();
                return localBytes[0] == remoteBytes[0] && localBytes[1] == remoteBytes[1] && localBytes[2] == remoteBytes[2];
            });
            if (!string.IsNullOrWhiteSpace(sameSubnet))
            {
                return sameSubnet;
            }
        }

        return candidates.FirstOrDefault() ?? string.Empty;
    }
}
