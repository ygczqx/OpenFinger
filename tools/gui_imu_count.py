from pathlib import Path

CTL = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control"


def patch(path, old, new, label):
    t = path.read_text(encoding="utf-8")
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    path.write_text(t.replace(old, new, 1), encoding="utf-8")
    print("patched:", label)


# ---------- 1) DiscoveryRuntime：OFQ 帧（含 0 颗的情况）也要上报 ----------
dr = CTL / "Core" / "DiscoveryRuntime.cs"
patch(dr, "    public event Action<string, uint, uint, int, double, double, double, double>? QuatReceived;",
'''    public event Action<string, uint, uint, int, double, double, double, double>? QuatReceived;

    // IMU 帧统计：来源 IP + 本帧上报的传感器数量（0 表示固件在线但一颗都没探测到）
    public event Action<string, int>? QuatFrameReceived;''',
      "QuatFrameReceived 事件")

patch(dr, '            if (TryParseQuatPacket(text,',
'''            if (TryParseQuatFrameCount(text, out var sensorCount))
            {
                QuatFrameReceived?.Invoke(sourceIp, sensorCount);
            }

            if (TryParseQuatPacket(text,''',
      "分发帧统计")

patch(dr, "    private static bool TryParseQuatPacket(",
'''    private static bool TryParseQuatFrameCount(string text, out int sensorCount)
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

    private static bool TryParseQuatPacket(''',
      "帧统计解析")

# ---------- 2) Backend：记录数量与时间戳 ----------
b = CTL / "MainWindow.Backend.cs"
patch(b, "    private readonly bool[] _quatSeen = new bool[6];",
'''    private readonly bool[] _quatSeen = new bool[6];
    private int _imuSensorCount;
    private DateTime _imuFrameUtc = DateTime.MinValue;''',
      "Backend 数量字段")

patch(b, '        _udpMonitor.QuatReceived += OnQuatReceived;',
'''        _udpMonitor.QuatReceived += OnQuatReceived;
        _udpMonitor.QuatFrameReceived += OnQuatFrameReceived;''',
      "订阅帧统计")

patch(b, '        _udpMonitor.QuatReceived -= OnQuatReceived;',
'''        _udpMonitor.QuatReceived -= OnQuatReceived;
        _udpMonitor.QuatFrameReceived -= OnQuatFrameReceived;''',
      "取消订阅帧统计")

patch(b, "    private void OnQuatReceived(",
'''    private void OnQuatFrameReceived(string sourceIp, int sensorCount)
    {
        _imuSensorCount = sensorCount;
        _imuFrameUtc = DateTime.UtcNow;
    }

    private void OnQuatReceived(''',
      "Backend 帧统计处理")

patch(b, "        ImuPageView?.UpdatePoses(quatW, quatX, quatY, quatZ, quatSeen, quatAge);",
'''        ImuPageView?.UpdatePoses(quatW, quatX, quatY, quatZ, quatSeen, quatAge,
            _imuSensorCount,
            _imuFrameUtc == DateTime.MinValue ? double.MaxValue : (DateTime.UtcNow - _imuFrameUtc).TotalSeconds);''',
      "Backend 推送数量")

# ---------- 3) ImuPage：状态文案区分“固件在线 0 颗” ----------
patch(CTL / "Pages" / "ImuPage.xaml.cs",
      '''    public void UpdatePoses(
        double[] w, double[] x, double[] y, double[] z,
        bool[] seen, double[] ageSeconds)''',
'''    public void UpdatePoses(
        double[] w, double[] x, double[] y, double[] z,
        bool[] seen, double[] ageSeconds,
        int sensorCount = -1, double frameAgeSeconds = double.MaxValue)''',
      "UpdatePoses 签名")

patch(CTL / "Pages" / "ImuPage.xaml.cs",
'''        QuatStatusText.Text = any
            ? $"数据正常（{ageSeconds[0]:0.00} s 前更新）"
            : "没有收到姿态数据（需 IMU 固件 0.1.0 及以上）";''',
'''        if (any)
        {
            QuatStatusText.Text = $"数据正常（{sensorCount} 颗在线，{ageSeconds[0]:0.00} s 前更新）";
            return;
        }

        if (frameAgeSeconds <= 2.0)
        {
            QuatStatusText.Text = sensorCount == 0
                ? "固件在线，但上报 0 颗 IMU：引脚未接 / 未供电 / 未在刷写页启用"
                : $"固件在线，上报 {sensorCount} 颗，但还没收到姿态数据";
            return;
        }

        QuatStatusText.Text = "没有收到任何 IMU 数据（检查固件是否为 IMU 版本、Wi-Fi 是否连上）";''',
      "ImuPage 状态文案")

print("done")
