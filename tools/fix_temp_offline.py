from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 离线时显示 "--"；在线时用缓存避免闪烁
rep("            ChipTempText = BuildChipTempText(ResolveChipTemp(device)),",
'''            ChipTempText = device.Online ? BuildChipTempText(ResolveChipTemp(device)) : "--",''',
    "离线显示 --")

# 2) 去掉“不用 -- 覆盖”的保险（现在缓存已保证在线不闪，离线要能变 --）
rep('''        if (snapshot.ChipTempText != "--" || target.ChipTempText == "--")
        {
            target.ChipTempText = snapshot.ChipTempText;
        }''',
'''        target.ChipTempText = snapshot.ChipTempText;''',
    "同步直接赋值")

p.write_text(t, encoding="utf-8")
print("done")
