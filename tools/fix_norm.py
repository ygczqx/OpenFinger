from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")
old = '''        bone_orientation = bone_orientation * (1.0 / std::sqrt(
            bone_orientation.w * bone_orientation.w + bone_orientation.x * bone_orientation.x
            + bone_orientation.y * bone_orientation.y + bone_orientation.z * bone_orientation.z));'''
new = '''        const double norm = std::sqrt(
            bone_orientation.w * bone_orientation.w + bone_orientation.x * bone_orientation.x
            + bone_orientation.y * bone_orientation.y + bone_orientation.z * bone_orientation.z);
        if (norm > 1e-9)
        {
            bone_orientation.w /= norm;
            bone_orientation.x /= norm;
            bone_orientation.y /= norm;
            bone_orientation.z /= norm;
        }'''
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: 归一化写法修正")
