from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 增加 curl 数组
rep("    private readonly double[] _imuSplay = new double[5];",
"""    private readonly double[] _imuSplay = new double[5];
    // IMU 弯曲度（0=伸直, 1=握紧），直接作为驱动的 bend
    private readonly double[] _imuCurl = new double[5];""",
    "curl 字段")

# 2) 计算 curl（在 splay 计算后顺便算）
rep('''            _imuSplay[index] = Math.Clamp(normalized, -1.0, 1.0);''',
'''            _imuSplay[index] = Math.Clamp(normalized, -1.0, 1.0);
            _imuCurl[index] = Math.Clamp(curl / 95.0, 0.0, 1.0);''',
    "计算 curl")

# 3) 发布时用 IMU curl 覆盖 bend
rep('''        var imuSide = ResolveImuHandSide();
        _runtimePublisher?.UpdateHand(
            "left",
            leftPresent,
            leftStale,
            leftBends,
            string.Equals(imuSide, "left", StringComparison.OrdinalIgnoreCase) ? _imuSplay : null);''',
'''        var imuSide = ResolveImuHandSide();
        var imuFresh = HasFreshImuPose();

        // IMU 固件没有电位器：有姿态数据时用 IMU 的 curl 直接驱动弯曲
        if (imuFresh && string.Equals(imuSide, "left", StringComparison.OrdinalIgnoreCase))
        {
            Array.Copy(_imuCurl, leftBends, _imuCurl.Length);
        }
        else if (imuFresh)
        {
            Array.Copy(_imuCurl, rightBends, _imuCurl.Length);
        }

        _runtimePublisher?.UpdateHand(
            "left",
            leftPresent,
            leftStale,
            leftBends,
            string.Equals(imuSide, "left", StringComparison.OrdinalIgnoreCase) ? _imuSplay : null);''',
    "覆盖 bend")

p.write_text(t, encoding="utf-8")
print("done")
