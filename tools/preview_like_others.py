from pathlib import Path

# 1) 预览页改为和"校准页"一样的写法：不自己起定时器、不找 DataContext，
#    由主窗口在周期刷新里调用 UpdateHand(...) 推数据。
p = Path("src/OpenFinger.Control/Pages/PreviewPage.xaml.cs")
t = p.read_text(encoding="utf-8")

t = t.replace('''using System.Windows.Threading;

''', "")
t = t.replace('''    private readonly List<RotateTransform3D> _jointRotations = new();
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) };
''', '''    private readonly List<RotateTransform3D> _jointRotations = new();
''')

old_ctor = t[t.index("    public PreviewPage()"):t.index("    private void BuildHand()")]
new_ctor = '''    public PreviewPage()
    {
        InitializeComponent();
        Loaded += (_, _) => BuildHand();
    }

    /// <summary>
    /// 由主窗口的周期刷新调用（与 CalibrationPage.UpdateButtonStates 同一套写法），
    /// 页面本身不持有定时器、也不主动去取数据。
    /// </summary>
    public void UpdateHand(IReadOnlyList<FingerRuntimeVm>? fingers)
    {
        if (fingers is null || fingers.Count < 5)
        {
            return;
        }

        if (_jointRotations.Count < 15)
        {
            BuildHand();
            if (_jointRotations.Count < 15)
            {
                return;
            }
        }

        for (var finger = 0; finger < 5; finger++)
        {
            var bend = Math.Clamp(fingers[finger].Bend, 0, 1);
            for (var segment = 0; segment < 3; segment++)
            {
                var rotation = _jointRotations[finger * 3 + segment];
                var angle = segment == 0 ? bend * 35 : bend * 55;
                if (rotation.Rotation is AxisAngleRotation3D axis)
                {
                    axis.Angle = angle;
                }
            }
        }
    }

'''
t = t.replace(old_ctor, new_ctor, 1)

# 删掉旧的 Refresh（含 DataContext 查找与定时器回调）
start = t.find("    private void Refresh()")
if start < 0:
    raise SystemExit("Refresh not found")
end = t.find("    private static GeometryModel3D Box(")
if end < 0:
    raise SystemExit("Box not found")
t = t[:start] + t[end:]

p.write_text(t, encoding="utf-8")
print("rewritten: PreviewPage code-behind (no timer, UpdateHand API)")

# 2) 主窗口周期刷新里推数据
b = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = b.read_text(encoding="utf-8")
old = '''        CalibrationPageView.UpdateButtonStates(
            GetPhysicalButtonFlags("left"),
            GetPhysicalButtonFlags("right"));
'''
new = '''        CalibrationPageView.UpdateButtonStates(
            GetPhysicalButtonFlags("left"),
            GetPhysicalButtonFlags("right"));
        // 预览页与校准页同一套写法：由这里周期推送实时手指数据。
        PreviewPageView.UpdateHand(_vm.RightFingers);
'''
if t.count(old) != 1:
    raise SystemExit("backend anchor count=" + str(t.count(old)))
b.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: FlushRuntimeUi -> PreviewPageView.UpdateHand")
