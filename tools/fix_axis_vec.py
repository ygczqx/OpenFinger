from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

old = '''    const vr::HmdVector3_t unit = { 1.0, 0.0, 0.0, };
    const vr::HmdVector3_t axis_vec = { AxisVector(axis).x, AxisVector(axis).y, AxisVector(axis).z };
    const double half = angle_rad * 0.5;
    const double s = std::sin(half);
    const vr::HmdQuaternion_t local = { std::cos(half), axis_vec.x * s, axis_vec.y * s, axis_vec.z * s };'''
new = '''    const vr::HmdQuaternion_t axis_q = AxisVector(axis);
    const double half = angle_rad * 0.5;
    const double s = std::sin(half);
    const vr::HmdQuaternion_t local = { std::cos(half), axis_q.x * s, axis_q.y * s, axis_q.z * s };'''
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
t = t.replace("    ComputeBoneTransform(orientation, position * orientation, out_transform);\n    (void)unit;", "    ComputeBoneTransform(orientation, position * orientation, out_transform);")
p.write_text(t, encoding="utf-8")
print("patched: 用四元数取轴")
