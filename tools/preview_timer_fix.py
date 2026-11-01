from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/PreviewPage.xaml.cs")
t = p.read_text(encoding="utf-8")
old = '''        Loaded += (_, _) => { BuildHand(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
        _timer.Tick += (_, _) => Refresh();
'''
new = '''        Loaded += (_, _) => { BuildHand(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
        // 页面被切走时（Visibility 变 Collapsed）必须停掉定时器，
        // 否则它会一直跑，抢 Dispatcher 资源甚至抛异常导致其它页面点不动。
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                BuildHand();
                _timer.Start();
            }
            else
            {
                _timer.Stop();
            }
        };
        _timer.Tick += (_, _) =>
        {
            try
            {
                Refresh();
            }
            catch
            {
                // 预览出错绝不能影响主界面。
                _timer.Stop();
            }
        };
'''
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: timer stops when hidden + guarded refresh")
