from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
lines = p.read_text(encoding="utf-8").splitlines(keepends=True)
for i, line in enumerate(lines):
    if "g_rightFingerRootCorrectionDegY = 45.0f;" in line:
        lines[i] = line.replace("45.0f", "0.0f")
    if "g_rightThumbRootCorrectionDegX = 135.0f;" in line:
        lines[i] = line.replace("135.0f", "0.0f")
    if "g_rightThumbRootCorrectionDegY = 105.0f;" in line:
        lines[i] = line.replace("105.0f", "0.0f")
    if "g_rightThumbRootCorrectionDegZ = 90.0f;" in line:
        lines[i] = line.replace("90.0f", "0.0f")
p.write_text("".join(lines), encoding="utf-8")
print("patched: 六项修正参数全部归零")
