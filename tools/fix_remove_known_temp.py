from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")
block = """

            if (existing.ChipTempC != status.ChipTempC)
            {
                existing.ChipTempC = status.ChipTempC;
                changed = true;
            }"""
n = t.count(block)
print("待删除块:", n)
t = t.replace(block, "")
p.write_text(t, encoding="utf-8")
print("removed")
