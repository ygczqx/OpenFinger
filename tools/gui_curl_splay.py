from pathlib import Path

CTL = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control"

# ---------- 1) XAML：3D 下方加一行 curl/splay 汇总 ----------
x = CTL / "Pages" / "ImuPage.xaml"
t = x.read_text(encoding="utf-8")

old = '<Viewport3D x:Name="HandViewport" Grid.Column="0" Width="320" Height="340" ClipToBounds="True" />'
new = '''<StackPanel Grid.Column="0">
                            <Viewport3D x:Name="HandViewport" Width="320" Height="320" ClipToBounds="True" />
                            <TextBlock x:Name="CurlSummaryText"
                                       Text="弯曲 / 张开：-"
                                       Foreground="{DynamicResource BrushSubText}"
                                       FontSize="12"
                                       TextAlignment="Center"
                                       TextWrapping="Wrap"
                                       Width="320"
                                       Margin="0,6,0,0" />
                        </StackPanel>'''
if t.count(old) != 1:
    raise SystemExit("xaml anchor count=" + str(t.count(old)))
t = t.replace(old, new, 1)
x.write_text(t, encoding="utf-8")
print("patched: XAML 加 curl/splay 汇总")

# ---------- 2) 代码：死区 + splay + 汇总 ----------
p = CTL / "Pages" / "ImuPage.xaml.cs"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 2.1 字段：splay 旋转 + 基线 + 数值
rep('''    private readonly AxisAngleRotation3D[] _joints = new AxisAngleRotation3D[FingerCount * 3];''',
'''    private readonly AxisAngleRotation3D[] _joints = new AxisAngleRotation3D[FingerCount * 3];
    private readonly AxisAngleRotation3D[] _splayRotation = new AxisAngleRotation3D[FingerCount];
    private readonly double[] _curlDeg = new double[FingerCount];
    private readonly double[] _splayDeg = new double[FingerCount];
    private readonly double[] _splayBaseline = new double[FingerCount];
    private readonly bool[] _splayBaselineReady = new bool[FingerCount];''',
    "字段")

# 2.2 curl 计算：加死区 + splay
rep('''            else if (handFresh)
            {
                // ImmersiveGloves：手指相对手背的姿态，pitch 即 curl
                var handQ = new Quaternion(w[0], x[0], y[0], z[0]);
                handQ.Normalize();
                var rel = Multiply(handQ, Conjugate(q));
                var curl = ToEuler(rel).Pitch;
                ApplyCurl(i, curl);
            }''',
'''            else if (handFresh)
            {
                var handQ = new Quaternion(w[0], x[0], y[0], z[0]);
                handQ.Normalize();

                // ① curl：手指相对手背姿态的 pitch（原样照 ImmersiveGloves）
                var rel = Multiply(handQ, Conjugate(q));
                var curlRaw = ToEuler(rel).Pitch;

                // ② 死区处理（照 ImmersiveGloves：接近伸直时数值乱跳）
                if (curlRaw > 60 && curlRaw < 181)
                {
                    curlRaw = -180;
                }
                else if (curlRaw > 0 && curlRaw <= 60)
                {
                    curlRaw = 0;
                }

                // 统一到 0~95：0=伸直，95=握紧
                var curl = Math.Clamp(curlRaw < 0 ? 95 + curlRaw : curlRaw, 0, 95);

                // ③ splay：先把 curl 从姿态里除掉，再取 yaw
                var curlRad = curl * Math.PI / 180.0;
                var curlQ = AxisAngle(curlRad, new Vector3D(1, 0, 0));
                var decurled = Multiply(curlQ, q);
                var decurledToHand = Multiply(handQ, Conjugate(decurled));
                var splayRaw = ToEuler(decurledToHand).Yaw;

                // 无磁力计 → yaw 会漂：手指接近伸直时用慢速跟踪把基线拉过去
                var fi = i - 1;
                if (!_splayBaselineReady[fi])
                {
                    _splayBaseline[fi] = splayRaw;
                    _splayBaselineReady[fi] = true;
                }
                else if (curl < 12)
                {
                    _splayBaseline[fi] += (splayRaw - _splayBaseline[fi]) * 0.02;
                }

                var splay = Math.Clamp(splayRaw - _splayBaseline[fi], -45, 45);

                _curlDeg[fi] = curl;
                _splayDeg[fi] = splay;
                ApplyCurl(i, curl);
                ApplySplay(fi, splay);
            }''',
    "curl 死区 + splay")

# 2.3 应用 splay
rep('''    /// <summary>把 curl（度）分配到三节：近节 45%、中节 35%、远节 20%。</summary>''',
'''    /// <summary>splay：手指根部绕 Z 轴张开/并拢。</summary>
    private void ApplySplay(int index, double splayDeg)
    {
        if (index < 0 || index >= FingerCount)
        {
            return;
        }

        var joint = _splayRotation[index];
        if (joint is not null)
        {
            joint.Angle = FingerSplayDeg[index] + splayDeg;
        }
    }

    /// <summary>把 curl（度）分配到三节：近节 45%、中节 35%、远节 20%。</summary>''',
    "ApplySplay")

# 2.4 手指根部的旋转改成可动（记录引用）
rep('''            var holder = new Model3DGroup();
            var ht = new Transform3DGroup();
            ht.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), FingerSplayDeg[f])));''',
'''            var holder = new Model3DGroup();
            var ht = new Transform3DGroup();
            var splayJoint = new AxisAngleRotation3D(new Vector3D(0, 0, 1), FingerSplayDeg[f]);
            _splayRotation[f] = splayJoint;
            ht.Children.Add(new RotateTransform3D(splayJoint));''',
    "splay 关节")

# 2.5 四元数轴角构造
rep('''    private static Quaternion Conjugate(Quaternion q) => new(-q.X, -q.Y, -q.Z, q.W);''',
'''    private static Quaternion AxisAngle(double radians, Vector3D axis)
    {
        var half = radians * 0.5;
        var sin = Math.Sin(half);
        return new Quaternion(axis.X * sin, axis.Y * sin, axis.Z * sin, Math.Cos(half));
    }

    private static Quaternion Conjugate(Quaternion q) => new(-q.X, -q.Y, -q.Z, q.W);''',
    "AxisAngle 构造")

# 2.6 汇总文字
rep('''        if (any)
        {
            QuatStatusText.Text = $"数据正常（{sensorCount} 颗在线，{ageSeconds[0]:0.00} s 前更新）";
            return;
        }''',
'''        UpdateCurlSummary();

        if (any)
        {
            QuatStatusText.Text = $"数据正常（{sensorCount} 颗在线，{ageSeconds[0]:0.00} s 前更新）";
            return;
        }''',
    "汇总调用")

rep('''    /// <summary>splay：手指根部绕 Z 轴张开/并拢。</summary>''',
'''    private void UpdateCurlSummary()
    {
        if (CurlSummaryText is null)
        {
            return;
        }

        var names = new[] { "拇指", "食指", "中指", "无名指", "小指" };
        var parts = new List<string>();
        for (var f = 0; f < FingerCount; f++)
        {
            if (_splayBaselineReady[f])
            {
                parts.Add($"{names[f]} {_curlDeg[f]:0}°/{_splayDeg[f]:+0;-0;0}°");
            }
        }

        CurlSummaryText.Text = parts.Count == 0
            ? "弯曲 / 张开：等待手指 IMU 数据"
            : "弯曲 / 张开：" + string.Join("   ", parts);
    }

    /// <summary>splay：手指根部绕 Z 轴张开/并拢。</summary>''',
    "汇总实现")

p.write_text(t, encoding="utf-8")
print("done")
