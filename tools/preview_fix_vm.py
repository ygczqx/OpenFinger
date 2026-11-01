from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/PreviewPage.xaml.cs")
t = p.read_text(encoding="utf-8")
old = '''        if (DataContext is not MainWindow owner)
        {
            return;
        }

        var fingers = owner.ViewModel?.Hands?.Right?.Fingers;
        if (fingers is null)
        {
            return;
        }
'''
new = '''        // 主窗口的 DataContext 就是主 ViewModel，逐级向上找，容错性更好。
        if (DataContext is not object context)
        {
            return;
        }

        var fingers = (context as OpenFinger.Control.Core.MainViewModel)?.Hands?.Right?.Fingers
            ?? (Window.GetWindow(this)?.DataContext as OpenFinger.Control.Core.MainViewModel)?.Hands?.Right?.Fingers;
        if (fingers is null)
        {
            return;
        }
'''
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: viewmodel lookup")
