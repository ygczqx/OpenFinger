from pathlib import Path

CTL = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control"


def patch(path, old, new, label):
    t = path.read_text(encoding="utf-8")
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    path.write_text(t.replace(old, new, 1), encoding="utf-8")
    print("patched:", label)


# ================= 1) DiscoveryRuntime：解析 OFIMU =================
dr = CTL / "Core" / "DiscoveryRuntime.cs"
t = dr.read_text(encoding="utf-8")

old = '    public event Action<string, SerialStatusDto>? HeartbeatReceived;'
new = '''    public event Action<string, SerialStatusDto>? HeartbeatReceived;

    // IMU：来源 IP + 序号 + 毫秒 + ax,ay,az(mg) + gx,gy,gz(0.001°/s)
    public event Action<string, uint, uint, int, int, int, int, int, int>? ImuReceived;'''
if t.count(old) != 1:
    raise SystemExit("imu event anchor")
t = t.replace(old, new, 1)

old = '''            if (TryParseHeartbeatPacket(text, out var heartbeat))'''
new = '''            if (TryParseImuPacket(text, out var imuSeq, out var imuMs, out var ax, out var ay, out var az, out var gx, out var gy, out var gz))
            {
                ImuReceived?.Invoke(sourceIp, imuSeq, imuMs, ax, ay, az, gx, gy, gz);
                continue;
            }

            if (TryParseHeartbeatPacket(text, out var heartbeat))'''
if t.count(old) != 1:
    raise SystemExit("imu dispatch anchor")
t = t.replace(old, new, 1)

old = '''    private static bool TryParseHeartbeatPacket(string text, out SerialStatusDto status)'''
new = '''    private static bool TryParseImuPacket(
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

    private static bool TryParseHeartbeatPacket(string text, out SerialStatusDto status)'''
if t.count(old) != 1:
    raise SystemExit("imu parser anchor")
t = t.replace(old, new, 1)
dr.write_text(t, encoding="utf-8")
print("patched: DiscoveryRuntime OFIMU")

# ================= 2) Backend：订阅 + 缓存 + 推送 =================
b = CTL / "MainWindow.Backend.cs"

# 2.1 字段
patch(b, "    private UdpRuntimeMonitor? _udpMonitor;",
'''    private UdpRuntimeMonitor? _udpMonitor;

    // 最近一帧 IMU（毫秒 + 加速度 mg + 角速度 0.001°/s）
    private readonly object _imuLock = new();
    private DateTime _imuUpdatedUtc = DateTime.MinValue;
    private int _imuAx, _imuAy, _imuAz, _imuGx, _imuGy, _imuGz;''',
    "Backend IMU 字段")

# 2.2 订阅
patch(b, '        _udpMonitor.HeartbeatReceived += OnHeartbeatReceived;',
'''        _udpMonitor.HeartbeatReceived += OnHeartbeatReceived;
        _udpMonitor.ImuReceived += OnImuReceived;''',
    "Backend 订阅 IMU")

patch(b, '        _udpMonitor.HeartbeatReceived -= OnHeartbeatReceived;',
'''        _udpMonitor.HeartbeatReceived -= OnHeartbeatReceived;
        _udpMonitor.ImuReceived -= OnImuReceived;''',
    "Backend 取消订阅 IMU")

# 2.3 处理函数 + 推送
patch(b, '    private void OnHeartbeatReceived(string sourceIp, SerialStatusDto status)',
'''    private void OnImuReceived(string sourceIp, uint seq, uint millis, int ax, int ay, int az, int gx, int gy, int gz)
    {
        lock (_imuLock)
        {
            _imuAx = ax;
            _imuAy = ay;
            _imuAz = az;
            _imuGx = gx;
            _imuGy = gy;
            _imuGz = gz;
            _imuUpdatedUtc = DateTime.UtcNow;
        }
    }

    private void OnHeartbeatReceived(string sourceIp, SerialStatusDto status)''',
    "Backend OnImuReceived")

# 2.4 FlushRuntimeUi 里推送（放在 Preview 那行后面）
patch(b, "        PreviewPageView?.UpdateHand(_vm.RightFingers);",
'''        PreviewPageView?.UpdateHand(_vm.RightFingers);

        int imuAx, imuAy, imuAz, imuGx, imuGy, imuGz;
        DateTime imuUtc;
        lock (_imuLock)
        {
            imuAx = _imuAx; imuAy = _imuAy; imuAz = _imuAz;
            imuGx = _imuGx; imuGy = _imuGy; imuGz = _imuGz;
            imuUtc = _imuUpdatedUtc;
        }

        ImuPageView?.UpdateImu(imuAx, imuAy, imuAz, imuGx, imuGy, imuGz,
            imuUtc == DateTime.MinValue ? double.MaxValue : (DateTime.UtcNow - imuUtc).TotalSeconds);''',
    "Backend 推送 IMU")

print("done")
