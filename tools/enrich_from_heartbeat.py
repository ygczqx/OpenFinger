from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 合并后再用心跳补全（实例方法，能用到 GetRecentHeartbeatStatus）
rep('''            var ordered = MergeDevices(devices)
                .OrderByDescending(item => item.Online)''',
'''            var mergedDevices = MergeDevices(devices);
            EnrichDevicesFromRecentHeartbeat(mergedDevices, nowUtc);

            var ordered = mergedDevices
                .OrderByDescending(item => item.Online)''',
    "调用补全")

# 2) 实现补全方法
rep('''    private static List<DiscoveryDevice> MergeDevices(IEnumerable<DiscoveryDevice> devices)''',
'''    /// <summary>
    /// 用最近的心跳把每台设备缺失的字段补齐。
    /// 之前是"先到的链路决定字段"，USB 离线时温度/电量/引脚都会缺；
    /// 这里逐字段补，缺什么补什么，不覆盖已有值。
    /// </summary>
    private void EnrichDevicesFromRecentHeartbeat(List<DiscoveryDevice> devices, DateTime nowUtc)
    {
        foreach (var device in devices)
        {
            var heartbeat = GetRecentHeartbeatStatus(device.Mac, device.DisplayName, device.StaIp, nowUtc);
            if (heartbeat is null)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(device.FirmwareVersion) && !string.IsNullOrWhiteSpace(heartbeat.FirmwareVersion))
            {
                device.FirmwareVersion = heartbeat.FirmwareVersion!;
            }

            if (device.ReportHz <= 0 && heartbeat.ReportHz > 0)
            {
                device.ReportHz = heartbeat.ReportHz;
            }

            if (device.ChipTempC <= 0 && heartbeat.ChipTempC > 0)
            {
                device.ChipTempC = heartbeat.ChipTempC;
            }

            if (!device.BatteryAvailable && heartbeat.BatteryAvailable)
            {
                device.BatteryAvailable = heartbeat.BatteryAvailable;
                device.BatteryPercent = heartbeat.BatteryPercent;
                device.BatteryMillivolts = heartbeat.BatteryMillivolts;
                device.BatteryChargingKnown = heartbeat.BatteryChargingKnown;
                device.BatteryCharging = heartbeat.BatteryCharging;
            }

            if (device.ThumbPin < 0 && heartbeat.ThumbPin >= 0)
            {
                device.ThumbPin = heartbeat.ThumbPin;
                device.IndexPin = heartbeat.IndexPin;
                device.MiddlePin = heartbeat.MiddlePin;
                device.RingPin = heartbeat.RingPin;
                device.PinkyPin = heartbeat.PinkyPin;
                device.JoystickVrxPin = heartbeat.JoystickVrxPin;
                device.JoystickVryPin = heartbeat.JoystickVryPin;
                device.JoystickSwPin = heartbeat.JoystickSwPin;
            }

            if (string.IsNullOrWhiteSpace(device.StaIp) && !string.IsNullOrWhiteSpace(heartbeat.StaIp))
            {
                device.StaIp = heartbeat.StaIp!;
            }
        }
    }

    private static List<DiscoveryDevice> MergeDevices(IEnumerable<DiscoveryDevice> devices)''',
    "补全方法实现")

p.write_text(t, encoding="utf-8")
print("done")
