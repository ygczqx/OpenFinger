from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")
old = """        if (imuFresh && string.Equals(imuSide, "left", StringComparison.OrdinalIgnoreCase))
        {
            Array.Copy(_imuCurl, leftBends, _imuCurl.Length);
        }
        else if (imuFresh)
        {
            Array.Copy(_imuCurl, rightBends, _imuCurl.Length);
        }"""
new = """        if (imuFresh && string.Equals(imuSide, "left", StringComparison.OrdinalIgnoreCase))
        {
            for (var i = 0; i < _imuCurl.Length && i < leftBends.Count; i++)
            {
                leftBends[i] = _imuCurl[i];
            }
        }
        else if (imuFresh)
        {
            for (var i = 0; i < _imuCurl.Length && i < rightBends.Count; i++)
            {
                rightBends[i] = _imuCurl[i];
            }
        }"""
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: 改用索引赋值")
