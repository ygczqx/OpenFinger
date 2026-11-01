from pathlib import Path

CTL = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control"


def patch(path, old, new, label):
    t = path.read_text(encoding="utf-8")
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    path.write_text(t.replace(old, new, 1), encoding="utf-8")
    print("patched:", label)


# ================= 1) DiscoveryRuntime：解析 OFQ =================
dr = CTL / "Core" / "DiscoveryRuntime.cs"
t = dr.read_text(encoding="utf-8")

old = '    public event Action<string, uint, uint, int, int, int, int, int, int>? ImuReceived;'
new = '''    public event Action<string, uint, uint, int, int, int, int, int, int>? ImuReceived;

    // 姿态四元数：来源 IP + 序号 + 毫秒 + 通道 + (w,x,y,z)
    public event Action<string, uint, uint, int, double, double, double, double>? QuatReceived;'''
if t.count(old) != 1:
    raise SystemExit("quat event anchor")
t = t.replace(old, new, 1)

old = '''            if (TryParseImuPacket(text,'''
new = '''            if (TryParseQuatPacket(text, out var qSeq, out var qMs, out var qChannel, out var qw, out var qx, out var qy, out var qz))
            {
                QuatReceived?.Invoke(sourceIp, qSeq, qMs, qChannel, qw, qx, qy, qz);
                continue;
            }

            if (TryParseImuPacket(text,'''
if t.count(old) != 1:
    raise SystemExit("quat dispatch anchor")
t = t.replace(old, new, 1)

old = '    private static bool TryParseImuPacket('
new = '''    private static bool TryParseQuatPacket(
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

    private static bool TryParseImuPacket('''
if t.count(old) != 1:
    raise SystemExit("quat parser anchor")
t = t.replace(old, new, 1)
dr.write_text(t, encoding="utf-8")
print("patched: DiscoveryRuntime OFQ")

# ================= 2) Backend：订阅 + 推送 =================
b = CTL / "MainWindow.Backend.cs"

patch(b, "    private int _imuAx, _imuAy, _imuAz, _imuGx, _imuGy, _imuGz;",
'''    private int _imuAx, _imuAy, _imuAz, _imuGx, _imuGy, _imuGz;

    // 最近一帧姿态四元数（通道 0）
    private readonly object _quatLock = new();
    private DateTime _quatUpdatedUtc = DateTime.MinValue;
    private double _quatW = 1, _quatX, _quatY, _quatZ;
    private bool _quatSeen;''',
      "Backend 四元数字段")

patch(b, '        _udpMonitor.ImuReceived += OnImuReceived;',
'''        _udpMonitor.ImuReceived += OnImuReceived;
        _udpMonitor.QuatReceived += OnQuatReceived;''',
      "Backend 订阅 OFQ")

patch(b, '        _udpMonitor.ImuReceived -= OnImuReceived;',
'''        _udpMonitor.ImuReceived -= OnImuReceived;
        _udpMonitor.QuatReceived -= OnQuatReceived;''',
      "Backend 取消订阅 OFQ")

patch(b, '    private void OnHeartbeatReceived(string sourceIp, SerialStatusDto status)',
'''    private void OnQuatReceived(string sourceIp, uint seq, uint millis, int channel,
        double qw, double qx, double qy, double qz)
    {
        if (channel != 0)
        {
            return;   // 目前只显示通道 0（手背/单传感器）
        }

        lock (_quatLock)
        {
            _quatW = qw;
            _quatX = qx;
            _quatY = qy;
            _quatZ = qz;
            _quatSeen = true;
            _quatUpdatedUtc = DateTime.UtcNow;
        }
    }

    private void OnHeartbeatReceived(string sourceIp, SerialStatusDto status)''',
      "Backend OnQuatReceived")

patch(b, '''        ImuPageView?.UpdateImu(imuAx, imuAy, imuAz, imuGx, imuGy, imuGz,
            imuUtc == DateTime.MinValue ? double.MaxValue : (DateTime.UtcNow - imuUtc).TotalSeconds);''',
'''        ImuPageView?.UpdateImu(imuAx, imuAy, imuAz, imuGx, imuGy, imuGz,
            imuUtc == DateTime.MinValue ? double.MaxValue : (DateTime.UtcNow - imuUtc).TotalSeconds);

        double quatW, quatX, quatY, quatZ;
        DateTime quatUtc;
        bool quatSeen;
        lock (_quatLock)
        {
            quatW = _quatW; quatX = _quatX; quatY = _quatY; quatZ = _quatZ;
            quatUtc = _quatUpdatedUtc;
            quatSeen = _quatSeen;
        }

        ImuPageView?.UpdateQuat(quatW, quatX, quatY, quatZ, quatSeen,
            quatUtc == DateTime.MinValue ? double.MaxValue : (DateTime.UtcNow - quatUtc).TotalSeconds);''',
      "Backend 推送四元数")

print("done")
