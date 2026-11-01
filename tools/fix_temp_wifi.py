from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 全局最后温度（跨路径兜底：USB 探测/已保存设备/心跳）
rep("    private readonly Dictionary<string, int> _lastChipTempById = new(StringComparer.OrdinalIgnoreCase);",
"""    private readonly Dictionary<string, int> _lastChipTempById = new(StringComparer.OrdinalIgnoreCase);
    // 全局最后一次温度（任何路径收到都记录），用于兜底：Wi-Fi 在线但某条快照路径没带温度
    private int _lastChipTempOverall = int.MinValue;
    private DateTime _lastChipTempUtc = DateTime.MinValue;""",
    "全局温度缓存")

# 2) 心跳到达时记录
rep('''    private void OnHeartbeatReceived(string sourceIp, SerialStatusDto status)
    {
        var nowUtc = DateTime.UtcNow;''',
'''    private void OnHeartbeatReceived(string sourceIp, SerialStatusDto status)
    {
        var nowUtc = DateTime.UtcNow;
        if (status.ChipTempC > 0)
        {
            _lastChipTempOverall = status.ChipTempC;
            _lastChipTempUtc = nowUtc;
        }
''',
    "心跳记录温度")

# 3) ResolveChipTemp 兜底
rep('''        return _lastChipTempById.TryGetValue(key, out var cached) ? cached : int.MinValue;''',
'''        if (_lastChipTempById.TryGetValue(key, out var cached))
        {
            return cached;
        }

        // 兜底：10 秒内任何路径收到的温度都可用（Wi-Fi 在线时主要靠这条）
        if (_lastChipTempOverall > 0 && (DateTime.UtcNow - _lastChipTempUtc).TotalSeconds <= 10)
        {
            return _lastChipTempOverall;
        }

        return int.MinValue;''',
    "兜底温度")

p.write_text(t, encoding="utf-8")
print("done")
