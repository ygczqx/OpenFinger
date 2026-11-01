from pathlib import Path

# 1) Rectangle 歧义 -> 别名
p = Path("src/OpenFinger.Control/Pages/ImuPage.xaml.cs")
t = p.read_text(encoding="utf-8")
if "using Rectangle =" not in t:
    t = t.replace("using Quaternion = System.Windows.Media.Media3D.Quaternion;",
                  "using Quaternion = System.Windows.Media.Media3D.Quaternion;\nusing Rectangle = System.Windows.Shapes.Rectangle;", 1)
    p.write_text(t, encoding="utf-8")
    print("patched: Rectangle 别名")

# 2) 后端不再推送原始加速度/角速度（卡片已删除）
b = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = b.read_text(encoding="utf-8")
old = '''        ImuPageView?.UpdateImu(imuAx, imuAy, imuAz, imuGx, imuGy, imuGz,
            imuUtc == DateTime.MinValue ? double.MaxValue : (DateTime.UtcNow - imuUtc).TotalSeconds);
'''
if t.count(old) != 1:
    raise SystemExit("UpdateImu call count=" + str(t.count(old)))
t = t.replace(old, "", 1)
b.write_text(t, encoding="utf-8")
print("patched: 删除 UpdateImu 调用")
