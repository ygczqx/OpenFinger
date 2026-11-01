from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")
old = "        ImuPageView?.UpdateImuOutputs(_imuCurl, _imuSplay, _imuStillSeconds);"
new = "        // IMU 页的 3D 预览与输出摘要已移除，这里不再推送"
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: 移除 UpdateImuOutputs 调用")
