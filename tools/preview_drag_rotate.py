from pathlib import Path

CTL = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control"

# ---------- XAML：加一层透明命中区承载鼠标拖拽，相机拉远 ----------
x = CTL / "Pages" / "PreviewPage.xaml"
t = x.read_text(encoding="utf-8")

old = '''                    <Viewport3D x:Name="HandViewport" Width="640" Height="440" HorizontalAlignment="Center" />'''
new = '''                    <Border x:Name="HandHost"
                            Width="640"
                            Height="440"
                            HorizontalAlignment="Center"
                            Background="Transparent"
                            Cursor="SizeAll"
                            MouseLeftButtonDown="OnHandMouseDown"
                            MouseLeftButtonUp="OnHandMouseUp"
                            MouseMove="OnHandMouseMove">
                        <Viewport3D x:Name="HandViewport" />
                    </Border>'''
if t.count(old) != 1:
    raise SystemExit("xaml viewport anchor count=" + str(t.count(old)))
t = t.replace(old, new, 1)

t = t.replace('Text="弯曲手指时，骨架会实时跟随（近节 / 中节 / 远节分别转动）。"',
              'Text="拖拽可旋转查看；弯曲手指时骨架实时跟随（掌骨 + 近节 / 中节 / 远节逐级转动）。"', 1)

x.write_text(t, encoding="utf-8")
print("patched: XAML 拖拽命中区 + 提示文字")

# ---------- 代码：旋转组 + 鼠标拖拽 + 相机拉远 ----------
p = CTL / "Pages" / "PreviewPage.xaml.cs"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 1) 字段
rep('''    private Model3DGroup? _handGroup;''',
'''    private Model3DGroup? _handGroup;
    private readonly AxisAngleRotation3D _rotateY = new(new Vector3D(0, 1, 0), -25);
    private readonly AxisAngleRotation3D _rotateX = new(new Vector3D(1, 0, 0), 12);
    private bool _dragging;
    private Point _lastMouse;''',
    "字段")

# 2) 相机拉远 + 旋转组
rep('''        HandViewport.Camera = new PerspectiveCamera(
            new Point3D(0.11, 0.10, 0.19),
            new Vector3D(-0.11, -0.07, -0.19),
            new Vector3D(0, 1, 0),
            42);''',
'''        // 相机再拉远一些，整只手完整入镜
        HandViewport.Camera = new PerspectiveCamera(
            new Point3D(0.20, 0.15, 0.30),
            new Vector3D(-0.20, -0.10, -0.30),
            new Vector3D(0, 1, 0),
            40);''',
    "相机")

rep('''        _handGroup = new Model3DGroup();
        root.Children.Add(_handGroup);''',
'''        // 旋转组：让整只手绕自身中心旋转（手的高度中点在 y≈0.048）
        var rotateGroup = new Model3DGroup();
        var rotateTransform = new Transform3DGroup();
        rotateTransform.Children.Add(new RotateTransform3D(_rotateX));
        rotateTransform.Children.Add(new RotateTransform3D(_rotateY));
        rotateGroup.Transform = rotateTransform;

        var centerer = new Model3DGroup { Transform = new TranslateTransform3D(0, -0.048, 0) };
        _handGroup = new Model3DGroup();
        centerer.Children.Add(_handGroup);
        rotateGroup.Children.Add(centerer);
        root.Children.Add(rotateGroup);''',
    "旋转组")

# 3) 鼠标拖拽处理
rep('''    private void EnsureBuilt()''',
'''    private void OnHandMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _dragging = true;
        _lastMouse = e.GetPosition(HandHost);
        HandHost.CaptureMouse();
    }

    private void OnHandMouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _dragging = false;
        HandHost.ReleaseMouseCapture();
    }

    private void OnHandMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        var now = e.GetPosition(HandHost);
        var dx = now.X - _lastMouse.X;
        var dy = now.Y - _lastMouse.Y;
        _lastMouse = now;

        _rotateY.Angle += dx * 0.55;
        _rotateX.Angle = Math.Clamp(_rotateX.Angle + dy * 0.55, -85, 85);
    }

    private void EnsureBuilt()''',
    "拖拽处理")

p.write_text(t, encoding="utf-8")
print("done")
