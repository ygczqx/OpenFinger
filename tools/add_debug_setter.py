from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

# 在文件末尾（namespace openfinger 内、匿名 namespace 之外）加调试设置函数
old = "} // namespace openfinger"
new = '''// 调试用：设置右手手指根的额外修正旋转（度）
void SetRightFingerRootCorrectionForDebug(float x_deg, float y_deg, float z_deg)
{
    g_rightFingerRootCorrectionDegX = x_deg;
    g_rightFingerRootCorrectionDegY = y_deg;
    g_rightFingerRootCorrectionDegZ = z_deg;
}

} // namespace openfinger'''
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: 调试设置函数")
