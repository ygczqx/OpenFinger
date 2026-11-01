from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/PreviewPage.xaml.cs")
t = p.read_text(encoding="utf-8")
old = '''        // 主窗口的 DataContext 就是主 ViewModel，逐级向上找，容错性更好。
        if (DataContext is not object context)
        {
            return;
        }

        var fingers = (context as OpenFinger.Control.MainVm)?.Hands?.Right?.Fingers
            ?? (Window.GetWindow(this)?.DataContext as OpenFinger.Control.MainVm)?.Hands?.Right?.Fingers;
        if (fingers is null)
        {
            return;
        }
'''
new = '''        var vm = DataContext as OpenFinger.Control.MainVm
            ?? Window.GetWindow(this)?.DataContext as OpenFinger.Control.MainVm;
        var fingers = vm?.RightFingers;
        if (fingers is null || fingers.Count < 5)
        {
            return;
        }
'''
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
t = t.replace(old, new, 1)

old2 = '''        DrawFinger(ThumbLine, new Point(186, 232), 62, fingers.Thumb?.Value ?? 0, -55, 58);
        DrawFinger(IndexLine, new Point(226, 204), 78, fingers.Index?.Value ?? 0, -8, 52);
        DrawFinger(MiddleLine, new Point(268, 198), 86, fingers.Middle?.Value ?? 0, 0, 56);
        DrawFinger(RingLine, new Point(308, 202), 78, fingers.Ring?.Value ?? 0, 8, 52);
        DrawFinger(PinkyLine, new Point(340, 214), 62, fingers.Pinky?.Value ?? 0, 16, 46);
'''
new2 = '''        DrawFinger(ThumbLine, new Point(186, 232), 62, fingers[0].Value, -55, 58);
        DrawFinger(IndexLine, new Point(226, 204), 78, fingers[1].Value, -8, 52);
        DrawFinger(MiddleLine, new Point(268, 198), 86, fingers[2].Value, 0, 56);
        DrawFinger(RingLine, new Point(308, 202), 78, fingers[3].Value, 8, 52);
        DrawFinger(PinkyLine, new Point(340, 214), 62, fingers[4].Value, 16, 46);
'''
if t.count(old2) != 1:
    raise SystemExit("draw anchor count=" + str(t.count(old2)))
t = t.replace(old2, new2, 1)
p.write_text(t, encoding="utf-8")
print("patched: use RightFingers collection")
