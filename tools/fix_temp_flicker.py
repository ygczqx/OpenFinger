from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 缓存字段
rep('''    private string _lastWifiPassword = string.Empty;''',
'''    private string _lastWifiPassword = string.Empty;

    // 最后已知的芯片温度（按设备 Id），避免某次快照没带温度时界面闪成 "--"
    private readonly Dictionary<string, int> _lastChipTempById = new(StringComparer.OrdinalIgnoreCase);''',
    "温度缓存字段")

# 2) 快照里使用缓存
rep("            ChipTempText = BuildChipTempText(device.ChipTempC),",
'''            ChipTempText = BuildChipTempText(ResolveChipTemp(device)),''',
    "快照用缓存")

# 3) 解析函数
rep("    private static string BuildChipTempText(int chipTempC)",
'''    /// <summary>优先用本次上报的温度；缺失时沿用该设备上次的有效值（避免闪成 --）。</summary>
    private int ResolveChipTemp(DiscoveryDevice device)
    {
        var key = string.IsNullOrWhiteSpace(device.Mac) ? device.Id : device.Mac;
        if (device.ChipTempC != int.MinValue && device.ChipTempC > 0)
        {
            _lastChipTempById[key] = device.ChipTempC;
            return device.ChipTempC;
        }

        return _lastChipTempById.TryGetValue(key, out var cached) ? cached : int.MinValue;
    }

    private static string BuildChipTempText(int chipTempC)''',
    "ResolveChipTemp")

# 4) 同步界面时也别用 "--" 覆盖已有数值
rep("        target.ChipTempText = snapshot.ChipTempText;",
'''        if (snapshot.ChipTempText != "--" || target.ChipTempText == "--")
        {
            target.ChipTempText = snapshot.ChipTempText;
        }''',
    "同步保留旧值")

p.write_text(t, encoding="utf-8")
print("done")
