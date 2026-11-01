from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

old_x = """float g_rightThumbRootCorrectionDegX = 0.0f;
float g_rightThumbRootCorrectionDegY = 0.0f;
float g_rightThumbRootCorrectionDegZ = 0.0f;"""
new_x = """// 网格搜索得到：拇指绕 X135 / Y105 / Z90 时朝 前+外 (0.58, 0.02, 0.82)
float g_rightThumbRootCorrectionDegX = 135.0f;
float g_rightThumbRootCorrectionDegY = 105.0f;
float g_rightThumbRootCorrectionDegZ = 90.0f;"""
if t.count(old_x) != 1:
    raise SystemExit("count=" + str(t.count(old_x)))
p.write_text(t.replace(old_x, new_x, 1), encoding="utf-8")
print("patched: 拇指修正默认值 X135 Y105 Z90")
