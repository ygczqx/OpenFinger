from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

old = '''    hand->fingers[0].metacarpal.swing.v[1] = static_cast<float>(DegToRad(13.0));
    hand->fingers[1].metacarpal.swing.v[1] = static_cast<float>(DegToRad(0.0));
    hand->fingers[2].metacarpal.swing.v[1] = static_cast<float>(DegToRad(-15.0));
    hand->fingers[3].metacarpal.swing.v[1] = static_cast<float>(DegToRad(-27.0));'''
new = '''    // 实验：横向张开改到 swing.v[0]（原 v[1] 转的是错的轴，导致四指指根挤在一起）
    hand->fingers[0].metacarpal.swing.v[0] = static_cast<float>(DegToRad(13.0));
    hand->fingers[1].metacarpal.swing.v[0] = static_cast<float>(DegToRad(0.0));
    hand->fingers[2].metacarpal.swing.v[0] = static_cast<float>(DegToRad(-15.0));
    hand->fingers[3].metacarpal.swing.v[0] = static_cast<float>(DegToRad(-27.0));
    hand->fingers[0].metacarpal.swing.v[1] = 0.0f;
    hand->fingers[1].metacarpal.swing.v[1] = 0.0f;
    hand->fingers[2].metacarpal.swing.v[1] = 0.0f;
    hand->fingers[3].metacarpal.swing.v[1] = 0.0f;'''
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: 张开改到 swing.v[0]（实验）")
