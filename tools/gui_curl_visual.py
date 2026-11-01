from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control" / "Pages" / "ImuPage.xaml.cs"
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 手指几何：指根(knuckle) + 默认指尖位置 + 掌心方向
rep('''    private static readonly (string Name, double X, double Y)[] DotLayout =
    {
        ("手背", 150, 235),
        ("拇指", 52, 196),
        ("食指", 106, 96),
        ("中指", 142, 74),
        ("无名指", 178, 88),
        ("小指", 214, 116),
    };''',
'''    private static readonly (string Name, double X, double Y)[] DotLayout =
    {
        ("手背", 150, 235),
        ("拇指", 52, 196),
        ("食指", 106, 96),
        ("中指", 142, 74),
        ("无名指", 178, 88),
        ("小指", 214, 116),
    };

    // 每个手指的"指根"位置（点会从指尖位置朝指根方向滑动，表示弯曲）
    private static readonly (double X, double Y)[] FingerBase =
    {
        (150, 235),   // 手背（不参与弯曲）
        (78, 214),    // 拇指根
        (106, 190),   // 食指根
        (142, 186),   // 中指根
        (178, 190),   // 无名指根
        (214, 196),   // 小指根
    };''',
    "手指几何表")

# 2) 保存弯曲量 + 记录点位置（供滑动使用）
rep('''    private readonly Ellipse[] _dots = new Ellipse[6];
    private readonly Line[] _needles = new Line[6];
    private bool _handBuilt;''',
'''    private readonly Ellipse[] _dots = new Ellipse[6];
    private readonly Line[] _needles = new Line[6];
    private readonly TextBlock[] _labels = new TextBlock[6];
    private readonly double[] _curlDeg = new double[6];
    private bool _handBuilt;''',
    "字段")

# 3) UpdatePoses：算 curl 并移动手指上的点
rep('''            var q = new Quaternion(w[i], x[i], y[i], z[i]);''',
'''            var q = new Quaternion(w[i], x[i], y[i], z[i]);
            if (i > 0 && seen[0] && ageSeconds[0] <= 2.0)
            {
                // ImmersiveGloves 算法：手指相对手背的姿态，pitch 即弯曲角
                var handQ = new Quaternion(w[0], x[0], y[0], z[0]);
                handQ.Normalize();
                var rel = Multiply(handQ, Conjugate(q));
                _curlDeg[i] = ToEuler(rel).Pitch;
            }
            else
            {
                _curlDeg[i] = 0;
            }''',
    "计算 curl")

rep('''            SetRow(i, $"{roll:0.0}°", $"{pitch:0.0}°", $"{yaw:0.0}°");
            UpdateDot(i, roll, pitch);''',
'''            SetRow(i, $"{roll:0.0}°", $"{pitch:0.0}°", $"{yaw:0.0}°");
            UpdateDot(i, roll, pitch);''',
    "占位")

# 4) UpdateDot：加入弯曲位移
rep('''    private void UpdateDot(int index, double roll, double pitch)
    {
        if (_dots[index] is null)
        {
            return;
        }''',
'''    private void UpdateDot(int index, double roll, double pitch)
    {
        if (_dots[index] is null)
        {
            return;
        }

        // 弯曲越多，点沿"指尖 -> 指根"方向滑动越多
        double cx = DotLayout[index].X;
        double cy = DotLayout[index].Y;
        if (index > 0)
        {
            var curl = Math.Clamp(Math.Abs(_curlDeg[index]), 0, 90) / 90.0;
            var bx = FingerBase[index].X;
            var by = FingerBase[index].Y;
            cx = DotLayout[index].X + (bx - DotLayout[index].X) * curl;
            cy = DotLayout[index].Y + (by - DotLayout[index].Y) * curl;
        }

        Canvas.SetLeft(_dots[index], cx - 11);
        Canvas.SetTop(_dots[index], cy - 11);
        Canvas.SetLeft(_labels[index], cx - 12);
        Canvas.SetTop(_labels[index], cy + 14);''',
    "点位移")

# 5) 指针使用滑动后的坐标
rep('''        const double radius = 11;
        _needles[index].X1 = DotLayout[index].X;
        _needles[index].Y1 = DotLayout[index].Y;
        _needles[index].X2 = DotLayout[index].X + dx / len * radius;
        _needles[index].Y2 = DotLayout[index].Y + dy / len * radius;''',
'''        const double radius = 11;
        _needles[index].X1 = cx;
        _needles[index].Y1 = cy;
        _needles[index].X2 = cx + dx / len * radius;
        _needles[index].Y2 = cy + dy / len * radius;''',
    "指针坐标")

# 6) 记录 label 以便一起移动
rep('''            Canvas.SetLeft(label, cx - 12);
            Canvas.SetTop(label, cy + 14);
            HandCanvas.Children.Add(label);''',
'''            Canvas.SetLeft(label, cx - 12);
            Canvas.SetTop(label, cy + 14);
            HandCanvas.Children.Add(label);
            _labels[i] = label;''',
    "记录 label")

# 7) 四元数工具
rep('''    private static (double Roll, double Pitch, double Yaw) ToEuler(Quaternion q)''',
'''    private static Quaternion Conjugate(Quaternion q) => new(-q.X, -q.Y, -q.Z, q.W);

    private static Quaternion Multiply(Quaternion a, Quaternion b) => new(
        a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z,
        a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
        a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
        a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W);

    private static (double Roll, double Pitch, double Yaw) ToEuler(Quaternion q)''',
    "四元数工具")

p.write_text(t, encoding="utf-8")
print("done")
