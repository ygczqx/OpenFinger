from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/PreviewPage.xaml.cs")
t = p.read_text(encoding="utf-8")

# using
if "using System.Windows.Input;" not in t:
    t = t.replace("using System.Windows.Controls;\n", "using System.Windows.Controls;\nusing System.Windows.Input;\n", 1)

# 构造函数里初始化相机交互
old = '''        InitializeComponent();
        Loaded += (_, _) => BuildHand();
'''
new = '''        InitializeComponent();
        Loaded += (_, _) => BuildHand();
        InitCameraControls();
'''
if t.count(old) != 1:
    raise SystemExit("ctor count=" + str(t.count(old)))
t = t.replace(old, new, 1)

# 字段
t = t.replace("    private OpenFinger.Control.Core.HandModel3D? _skinnedHand;\n",
"""    private OpenFinger.Control.Core.HandModel3D? _skinnedHand;

    // 相机轨道参数：yaw/pitch 决定方向，distance 决定远近，target 决定看向哪里
    private double _camYaw = 28;
    private double _camPitch = 22;
    private double _camDistance = 7.2;
    private Point3D _camTarget = new(0, 0.6, 0);
    private Point _lastMouse;
    private bool _orbiting;
    private bool _panning;
""", 1)

# 交互方法
anchor = "    private void BuildHand()"
methods = '''    /// <summary>
    /// 鼠标交互：滚轮缩放、左键拖动旋转、右键拖动平移。
    /// </summary>
    private void InitCameraControls()
    {
        HandViewport.MouseWheel += OnViewportMouseWheel;
        HandViewport.MouseLeftButtonDown += OnViewportMouseLeftDown;
        HandViewport.MouseLeftButtonUp += OnViewportMouseLeftUp;
        HandViewport.MouseRightButtonDown += OnViewportMouseRightDown;
        HandViewport.MouseRightButtonUp += OnViewportMouseRightUp;
        HandViewport.MouseMove += OnViewportMouseMove;
        HandViewport.MouseLeave += (_, _) => { _orbiting = false; _panning = false; };
        ApplyCamera();
    }

    private void OnViewportMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var factor = e.Delta > 0 ? 0.88 : 1.14;
        _camDistance = Math.Clamp(_camDistance * factor, 1.6, 24);
        ApplyCamera();
        e.Handled = true;
    }

    private void OnViewportMouseLeftDown(object sender, MouseButtonEventArgs e)
    {
        _orbiting = true;
        _lastMouse = e.GetPosition(HandViewport);
        HandViewport.CaptureMouse();
        e.Handled = true;
    }

    private void OnViewportMouseLeftUp(object sender, MouseButtonEventArgs e)
    {
        _orbiting = false;
        HandViewport.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void OnViewportMouseRightDown(object sender, MouseButtonEventArgs e)
    {
        _panning = true;
        _lastMouse = e.GetPosition(HandViewport);
        HandViewport.CaptureMouse();
        e.Handled = true;
    }

    private void OnViewportMouseRightUp(object sender, MouseButtonEventArgs e)
    {
        _panning = false;
        HandViewport.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void OnViewportMouseMove(object sender, MouseEventArgs e)
    {
        if (!_orbiting && !_panning)
        {
            return;
        }

        var now = e.GetPosition(HandViewport);
        var dx = now.X - _lastMouse.X;
        var dy = now.Y - _lastMouse.Y;
        _lastMouse = now;

        if (_orbiting)
        {
            _camYaw += dx * 0.4;
            _camPitch = Math.Clamp(_camPitch - dy * 0.4, -85, 85);
        }
        else
        {
            // 平移：沿相机的右方向与上方向移动目标点
            var rad = Math.PI / 180.0;
            var right = new Vector3D(Math.Cos(_camYaw * rad), 0, -Math.Sin(_camYaw * rad));
            var up = new Vector3D(0, 1, 0);
            var scale = _camDistance * 0.0016;
            _camTarget += right * (-dx * scale) + up * (dy * scale);
        }

        ApplyCamera();
    }

    private void ApplyCamera()
    {
        var rad = Math.PI / 180.0;
        var cosPitch = Math.Cos(_camPitch * rad);
        var offset = new Vector3D(
            _camDistance * cosPitch * Math.Sin(_camYaw * rad),
            _camDistance * Math.Sin(_camPitch * rad),
            _camDistance * cosPitch * Math.Cos(_camYaw * rad));

        HandCamera.Position = _camTarget + offset;
        HandCamera.LookDirection = -offset;
        HandCamera.UpDirection = new Vector3D(0, 1, 0);
        HandCamera.FieldOfView = 38;
    }

'''
if t.count(anchor) != 1:
    raise SystemExit("method anchor count=" + str(t.count(anchor)))
t = t.replace(anchor, methods + anchor, 1)
p.write_text(t, encoding="utf-8")
print("patched: camera mouse controls")
