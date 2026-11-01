import re
from pathlib import Path

# 1) XAML：删除"手套震动设置"卡片
p = Path("src/OpenFinger.Control/Pages/CalibrationPage.xaml")
t = p.read_text(encoding="utf-8")
start = t.find("手套震动设置")
if start < 0:
    print("XAML 里没有该卡片，跳过")
else:
    # 往上找 <Border
    b = t.rfind("<Border", 0, start)
    # 往下找配对的 </Border>
    depth = 0
    i = b
    while i < len(t):
        if t.startswith("<Border", i):
            depth += 1
            i += 7
            continue
        if t.startswith("</Border>", i):
            depth -= 1
            i += 9
            if depth == 0:
                break
            continue
        i += 1
    end = i
    # 连同尾部空行一起删
    while end < len(t) and t[end] in "\r\n":
        end += 1
    t = t[:b] + t[end:]
    p.write_text(t, encoding="utf-8")
    print("patched: 删除 XAML 手套震动设置卡片")

# 2) 代码后置：删除相关方法
p = Path("src/OpenFinger.Control/Pages/CalibrationPage.xaml.cs")
t = p.read_text(encoding="utf-8")
if "OnHapticSettingsChanged" in t:
    s = t.find("    private bool _suppressHapticSettings;")
    if s < 0:
        s = t.find("    private void OnHapticSettingsChanged")
    e = t.find("    public void SetAdvancedMode(bool enabled)")
    if s < 0 or e < 0 or e <= s:
        raise SystemExit("找不到要删除的代码块")
    t = t[:s] + t[e:]
    p.write_text(t, encoding="utf-8")
    print("patched: 删除代码后置里的震动设置方法")

# 3) 后端：删除 ApplyHapticSettings
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")
if "ApplyHapticSettings(int duty" in t:
    s = t.find("    /// <summary>把震动强度/时间通过 UDP 下发给当前设备")
    if s < 0:
        s = t.find("    public void ApplyHapticSettings")
    e = t.find("    public void NotifyRoleEdited(DeviceVm? device)")
    if s < 0 or e < 0 or e <= s:
        raise SystemExit("找不到后端方法块")
    t = t[:s] + t[e:]
    p.write_text(t, encoding="utf-8")
    print("patched: 删除 Backend ApplyHapticSettings")

print("残留检查:", Path("src/OpenFinger.Control/Pages/CalibrationPage.xaml").read_text(encoding="utf-8").count("手套震动设置"))
