from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

old = """// 四指（食指~小指）：实测绕 Y 轴 45° 后正好朝前
float g_rightFingerRootCorrectionDegX = 0.0f;
float g_rightFingerRootCorrectionDegY = 45.0f;
float g_rightFingerRootCorrectionDegZ = 0.0f;

// 网格搜索得到：拇指绕 X135 / Y105 / Z90 时朝 前+外 (0.58, 0.02, 0.82)
float g_rightThumbRootCorrectionDegX = 135.0f;
float g_rightThumbRootCorrectionDegY = 105.0f;
float g_rightThumbRootCorrectionDegZ = 90.0f;"""
new = """// 右手手指根修正旋转：全部归零 = 回到未修正的状态
float g_rightFingerRootCorrectionDegX = 0.0f;
float g_rightFingerRootCorrectionDegY = 0.0f;
float g_rightFingerRootCorrectionDegZ = 0.0f;

float g_rightThumbRootCorrectionDegX = 0.0f;
float g_rightThumbRootCorrectionDegY = 0.0f;
float g_rightThumbRootCorrectionDegZ = 0.0f;"""
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: 修正旋转全部归零")
