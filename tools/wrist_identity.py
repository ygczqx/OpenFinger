from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

old = "    out_transforms[eBone_Wrist].orientation = { -0.055147f, -0.078608f, -0.920279f, 0.379296f };"
new = """    // 腕骨参考旋转改为单位四元数（原来的 Valve 参考旋转会把整只手扭转约 90~180°）
    out_transforms[eBone_Wrist].orientation = { 1.0f, 0.0f, 0.0f, 0.0f };"""
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: 腕骨旋转改为单位四元数 (1,0,0,0)")
