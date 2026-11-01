from pathlib import Path

CTL = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control"
p = CTL / "Pages" / "PreviewPage.xaml.cs"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 1) 数据表：改成「每指独立根部位置 + 侧张 + 前倾」
rep('''    // 五指根部的 X 位置（右手：拇指在 -X，小指在 +X）
    private static readonly double[] FingerX = { -0.032, -0.011, 0.011, 0.032, 0.051 };
    // 三段长度：近节 / 中节 / 远节（拇指稍短）
    private static readonly double[] FingerLengths = { 0.026, 0.022, 0.018 };
    // 五指粗细
    private static readonly double[] FingerWidth = { 0.0150, 0.0140, 0.0132, 0.0124, 0.0112 };
    // 五指外张角（绕 Z 轴，度）
    private static readonly double[] FingerSpread = { -52, -10, -2, 6, 14 };
    // 三关节在满弯曲时的角度（近节 / 中节 / 远节）
    private static readonly double[] JointAngles = { 38, 62, 46 };

    private const double KnuckleY = 0.042;   // 掌指关节高度''',
'''    // 五指根部位置（右手：拇指在 -X 且靠掌根；小指在 +X 靠掌远端）
    // 掌平面为 XY，手心朝 +Z
    private static readonly Point3D[] FingerRoot =
    {
        new(-0.042, 0.016, 0.008),   // 拇指：偏低、偏前
        new(-0.012, 0.043, 0.000),   // 食指
        new( 0.010, 0.045, 0.000),   // 中指
        new( 0.031, 0.043, 0.000),   // 无名指
        new( 0.050, 0.039, 0.000),   // 小指
    };

    // 三段长度：近节 / 中节 / 远节
    private static readonly double[] FingerLengths = { 0.026, 0.022, 0.018 };

    // 五指长度缩放（拇指明显短一截）
    private static readonly double[] FingerScale = { 0.82, 1.00, 1.04, 0.97, 0.86 };

    // 五指粗细
    private static readonly double[] FingerWidth = { 0.0165, 0.0140, 0.0132, 0.0124, 0.0112 };

    // 侧向张开角（绕 Z 轴，度）
    private static readonly double[] FingerSpread = { -30, -9, -1, 7, 15 };

    // 前倾角（绕 X 轴，度）：拇指要抬出掌面，指向斜前方
    private static readonly double[] FingerTilt = { 34, 0, 0, 0, 0 };

    // 三关节在满弯曲时的角度（近节 / 中节 / 远节）
    private static readonly double[] JointAngles = { 38, 62, 46 };''',
    "数据表")

# 2) BuildFinger：用新表
rep('''        var width = FingerWidth[index];
        var chain = BuildSegment(index, 0, width);

        // 手指根部：先按外张角绕 Z 转，再平移到掌指关节
        var holder = new Model3DGroup();
        var holderTransform = new Transform3DGroup();
        holderTransform.Children.Add(new RotateTransform3D(
            new AxisAngleRotation3D(new Vector3D(0, 0, 1), FingerSpread[index])));
        holderTransform.Children.Add(new TranslateTransform3D(FingerX[index], KnuckleY, 0));
        holder.Transform = holderTransform;
        holder.Children.Add(chain);

        _handGroup.Children.Add(holder);''',
'''        var width = FingerWidth[index];
        var chain = BuildSegment(index, 0, width);

        // 手指根部姿态：先侧张（绕 Z），再前倾（绕 X），最后平移到指根
        var holder = new Model3DGroup();
        var holderTransform = new Transform3DGroup();
        holderTransform.Children.Add(new RotateTransform3D(
            new AxisAngleRotation3D(new Vector3D(0, 0, 1), FingerSpread[index])));
        holderTransform.Children.Add(new RotateTransform3D(
            new AxisAngleRotation3D(new Vector3D(1, 0, 0), FingerTilt[index])));

        var root = FingerRoot[index];
        holderTransform.Children.Add(new TranslateTransform3D(root.X, root.Y, root.Z));
        holder.Transform = holderTransform;
        holder.Children.Add(chain);

        _handGroup.Children.Add(holder);''',
    "BuildFinger 根部姿态")

# 3) BuildSegment：按手指缩放长度
rep('''    private Model3DGroup BuildSegment(int finger, int segment, double width)
    {
        var length = FingerLengths[segment];''',
'''    private Model3DGroup BuildSegment(int finger, int segment, double width)
    {
        var length = FingerLengths[segment] * FingerScale[finger];''',
    "BuildSegment 长度缩放")

# 4) 手掌/腕部尺寸跟着拇指根部微调
rep('''        _handGroup.Children.Add(Box(0.062, 0.024, 0.034, _bodyMaterial, new Point3D(0, 0.010, 0)));
        _handGroup.Children.Add(Box(0.086, 0.018, 0.076, _bodyMaterial, new Point3D(0, 0.030, 0)));''',
'''        _handGroup.Children.Add(Box(0.058, 0.024, 0.032, _bodyMaterial, new Point3D(0, 0.010, 0)));
        _handGroup.Children.Add(Box(0.090, 0.020, 0.072, _bodyMaterial, new Point3D(0, 0.031, 0)));
        // 拇指根部的小鱼际隆起，让拇指衔接更自然
        _handGroup.Children.Add(Box(0.022, 0.018, 0.026, _bodyMaterial, new Point3D(-0.040, 0.022, 0.006)));''',
    "手掌几何")

p.write_text(t, encoding="utf-8")
print("done")
