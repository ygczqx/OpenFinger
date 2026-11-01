from pathlib import Path

dr = Path("src/OpenFinger.Control/Core/DiscoveryRuntime.cs")
t = dr.read_text(encoding="utf-8")

def rep(path_text, old, new, label):
    global t
    if path_text.count(old) != 1:
        raise SystemExit(f"[{label}] count={path_text.count(old)}")
    return path_text.replace(old, new, 1)

# 1) 批量发布支持
t = rep(t, '''    private void PublishLocked()
    {
        if (_disposed || Port <= 0)''',
'''    /// <summary>批量更新：Begin 之后所有 Update* 都不发包，End 时发一次。</summary>
    public void BeginBatch()
    {
        lock (_lock)
        {
            _suspendPublish = true;
        }
    }

    public void EndBatch()
    {
        lock (_lock)
        {
            _suspendPublish = false;
            PublishLocked();
        }
    }

    private void PublishLocked()
    {
        if (_suspendPublish)
        {
            return;
        }

        if (_disposed || Port <= 0)''',
    "BeginBatch/EndBatch")

t = rep(t, "    private readonly object _lock = new();",
        "    private readonly object _lock = new();\n    private bool _suspendPublish;",
        "字段")

dr.write_text(t, encoding="utf-8")
print("patched: DiscoveryRuntime 批量发布")

# 2) 后端：一次刷新只发一帧
b = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
s = b.read_text(encoding="utf-8")

old = """        var leftCache = SnapshotRuntimeCache("left");
        var rightCache = SnapshotRuntimeCache("right");"""
new = """        _runtimePublisher?.BeginBatch();
        _fingerTestPublisher?.BeginBatch();

        var leftCache = SnapshotRuntimeCache("left");
        var rightCache = SnapshotRuntimeCache("right");"""
if s.count(old) != 1:
    raise SystemExit("batch begin count=" + str(s.count(old)))
s = s.replace(old, new, 1)

old2 = """        _fingerTestPublisher?.UpdateVirtualButtons("right", rightGestureButtons.TriggerClick, rightGestureButtons.GripClick, rightGestureButtons.PrimaryClick, rightGestureButtons.SecondaryClick, rightGestureButtons.SystemClick);
    }"""
new2 = """        _fingerTestPublisher?.UpdateVirtualButtons("right", rightGestureButtons.TriggerClick, rightGestureButtons.GripClick, rightGestureButtons.PrimaryClick, rightGestureButtons.SecondaryClick, rightGestureButtons.SystemClick);

        _runtimePublisher?.EndBatch();
        _fingerTestPublisher?.EndBatch();
    }"""
if s.count(old2) != 1:
    raise SystemExit("batch end count=" + str(s.count(old2)))
s = s.replace(old2, new2, 1)
b.write_text(s, encoding="utf-8")
print("patched: 后端批量包裹")
