from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 基线字段
rep("    private readonly double[] _imuCurl = new double[5];",
"""    private readonly double[] _imuCurl = new double[5];
    // curl 基线（IMU 安装角度带来的固定偏移），连上后前若干帧自动标定
    private readonly double[] _imuCurlBaseline = new double[5];
    private readonly int[] _imuCurlBaselineSamples = new int[5];""",
    "基线字段")

# 2) 计算时减基线
rep("            _imuCurl[index] = Math.Clamp(curl / 95.0, 0.0, 1.0);",
"""            // 前 25 帧当作静止，取平均作为基线（抵消 IMU 安装角偏移）
            if (_imuCurlBaselineSamples[index] < 25)
            {
                _imuCurlBaselineSamples[index]++;
                _imuCurlBaseline[index] += (curl - _imuCurlBaseline[index]) / _imuCurlBaselineSamples[index];
            }

            var curlCorrected = Math.Clamp(curl - _imuCurlBaseline[index], 0.0, 95.0);
            _imuCurl[index] = curlCorrected / 95.0;""",
    "减基线")

p.write_text(t, encoding="utf-8")
print("done")
