from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 字段：IMU splay 结果与基线
rep("    private int _imuSensorCount;",
"""    private int _imuSensorCount;
    // IMU 张开角（-1..1）与漂移抑制基线（按手指）
    private readonly double[] _imuSplay = new double[5];
    private readonly double[] _imuSplayBaseline = new double[5];
    private readonly bool[] _imuSplayBaselineReady = new bool[5];""",
    "IMU splay 字段")

# 2) 计算函数
rep("    private void OnQuatFrameReceived(string sourceIp, int sensorCount)",
'''    /// <summary>
    /// 从 6 路四元数算出五指张开量（-1..1）。
    /// 算法照 ImmersiveGloves：先除掉 curl，再取相对手背的 yaw；没有磁力计所以靠慢速基线抑制漂移。
    /// </summary>
    private void UpdateImuSplay()
    {
        var handSeen = _quatSeen[0] && (DateTime.UtcNow - _quatUpdatedUtc[0]).TotalSeconds <= 2.0;
        if (!handSeen)
        {
            return;
        }

        var hand = new System.Windows.Media.Media3D.Quaternion(_quatW[0], _quatX[0], _quatY[0], _quatZ[0]);
        if (hand.W * hand.W + hand.X * hand.X + hand.Y * hand.Y + hand.Z * hand.Z < 1e-9)
        {
            return;
        }

        hand.Normalize();

        for (var finger = 1; finger <= 5; finger++)
        {
            var index = finger - 1;
            if (!_quatSeen[finger] || (DateTime.UtcNow - _quatUpdatedUtc[finger]).TotalSeconds > 2.0)
            {
                _imuSplay[index] = 0.0;
                continue;
            }

            var q = new System.Windows.Media.Media3D.Quaternion(_quatW[finger], _quatX[finger], _quatY[finger], _quatZ[finger]);
            if (q.W * q.W + q.X * q.X + q.Y * q.Y + q.Z * q.Z < 1e-9)
            {
                continue;
            }

            q.Normalize();

            var rel = MultiplyQuat(hand, ConjugateQuat(q));
            var curl = PitchDegrees(rel);
            if (curl > 60 && curl < 181)
            {
                curl = -180;
            }
            else if (curl > 0 && curl <= 60)
            {
                curl = 0;
            }

            curl = Math.Clamp(curl < 0 ? 95 + curl : curl, 0, 95);

            var half = curl * Math.PI / 360.0;
            var curlQ = new System.Windows.Media.Media3D.Quaternion(Math.Sin(half), 0, 0, Math.Cos(half));
            var decurled = MultiplyQuat(curlQ, q);
            var splayRaw = YawDegrees(MultiplyQuat(hand, ConjugateQuat(decurled)));

            if (!_imuSplayBaselineReady[index])
            {
                _imuSplayBaseline[index] = splayRaw;
                _imuSplayBaselineReady[index] = true;
            }
            else if (curl < 12)
            {
                _imuSplayBaseline[index] += (splayRaw - _imuSplayBaseline[index]) * 0.02;
            }

            _imuSplay[index] = Math.Clamp((splayRaw - _imuSplayBaseline[index]) / 45.0, -1.0, 1.0);
        }
    }

    private static System.Windows.Media.Media3D.Quaternion ConjugateQuat(System.Windows.Media.Media3D.Quaternion q)
        => new(-q.X, -q.Y, -q.Z, q.W);

    private static System.Windows.Media.Media3D.Quaternion MultiplyQuat(
        System.Windows.Media.Media3D.Quaternion a, System.Windows.Media.Media3D.Quaternion b) => new(
        a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z,
        a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
        a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
        a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W);

    private static double PitchDegrees(System.Windows.Media.Media3D.Quaternion q)
    {
        var sinP = Math.Clamp(2 * (q.W * q.Y - q.Z * q.X), -1, 1);
        return Math.Asin(sinP) * 180.0 / Math.PI;
    }

    private static double YawDegrees(System.Windows.Media.Media3D.Quaternion q)
        => Math.Atan2(2 * (q.W * q.Z + q.X * q.Y), 1 - 2 * (q.Y * q.Y + q.Z * q.Z)) * 180.0 / Math.PI;

    private void OnQuatFrameReceived(string sourceIp, int sensorCount)''',
    "UpdateImuSplay 实现")

# 3) 发布时带上 splay
rep("        var leftGestureButtons = EvaluateGestureButtons(\"left\", leftPresent, leftStale, leftBends);",
"""        UpdateImuSplay();
        var leftGestureButtons = EvaluateGestureButtons("left", leftPresent, leftStale, leftBends);""",
    "发布前计算 splay")

rep('        _runtimePublisher?.UpdateHand("right", rightPresent, rightStale, rightBends);',
    '        _runtimePublisher?.UpdateHand("right", rightPresent, rightStale, rightBends, _imuSplay);',
    "right 带 splay")

p.write_text(t, encoding="utf-8")
print("done")
