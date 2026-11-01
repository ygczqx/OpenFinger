from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

old = '''void ComputeBoneTransformMetacarpal(
    HandSide side,
    const vr::HmdQuaternion_t& orientation,
    float joint_length,
    vr::VRBoneTransform_t* out_transform)
{
    const vr::HmdVector3_t offset = { joint_length, 0.0f, 0.0f };

    // Source: Valve handskeletonsimulation sample.
    const vr::HmdQuaternion_t magic = { 0.5, 0.5, -0.5, 0.5 };
    vr::HmdQuaternion_t bone_orientation = magic * orientation;
    vr::HmdVector3_t bone_position = offset * bone_orientation;

    if (side == HandSide::Right)
    {
        // Source: Valve handskeletonsimulation sample. The right hand mirrors the left-hand reference pose.
        std::swap(bone_orientation.w, bone_orientation.x);
        std::swap(bone_orientation.y, bone_orientation.z);
        bone_orientation.x *= -1.0;
        bone_orientation.z *= -1.0;
        bone_position.v[0] *= -1.0f;
    }

    ComputeBoneTransform(bone_orientation, bone_position, out_transform);
}'''

new = '''// 右手手指根（掌骨）额外的修正旋转角度，绕 X 轴。调试用，可随时改。
float g_rightFingerRootCorrectionDegX = 90.0f;
float g_rightFingerRootCorrectionDegY = 0.0f;
float g_rightFingerRootCorrectionDegZ = 0.0f;

vr::HmdQuaternion_t QuaternionFromAxisAngleDegrees(double degrees, double ax, double ay, double az)
{
    const double half = DegToRad(degrees) * 0.5;
    const double s = std::sin(half);
    return { std::cos(half), ax * s, ay * s, az * s };
}

void ComputeBoneTransformMetacarpal(
    HandSide side,
    const vr::HmdQuaternion_t& orientation,
    float joint_length,
    vr::VRBoneTransform_t* out_transform)
{
    const vr::HmdVector3_t offset = { joint_length, 0.0f, 0.0f };

    // Source: Valve handskeletonsimulation sample.
    const vr::HmdQuaternion_t magic = { 0.5, 0.5, -0.5, 0.5 };
    vr::HmdQuaternion_t bone_orientation = magic * orientation;

    if (side == HandSide::Right)
    {
        // Source: Valve handskeletonsimulation sample. The right hand mirrors the left-hand reference pose.
        std::swap(bone_orientation.w, bone_orientation.x);
        std::swap(bone_orientation.y, bone_orientation.z);
        bone_orientation.x *= -1.0;
        bone_orientation.z *= -1.0;

        // 右手手指根的额外修正旋转（绕本地 X / Y / Z）
        if (g_rightFingerRootCorrectionDegX != 0.0f)
        {
            bone_orientation = bone_orientation * QuaternionFromAxisAngleDegrees(g_rightFingerRootCorrectionDegX, 1.0, 0.0, 0.0);
        }
        if (g_rightFingerRootCorrectionDegY != 0.0f)
        {
            bone_orientation = bone_orientation * QuaternionFromAxisAngleDegrees(g_rightFingerRootCorrectionDegY, 0.0, 1.0, 0.0);
        }
        if (g_rightFingerRootCorrectionDegZ != 0.0f)
        {
            bone_orientation = bone_orientation * QuaternionFromAxisAngleDegrees(g_rightFingerRootCorrectionDegZ, 0.0, 0.0, 1.0);
        }

        bone_orientation = bone_orientation * (1.0 / std::sqrt(
            bone_orientation.w * bone_orientation.w + bone_orientation.x * bone_orientation.x
            + bone_orientation.y * bone_orientation.y + bone_orientation.z * bone_orientation.z));
    }

    const vr::HmdVector3_t bone_position = offset * bone_orientation;
    ComputeBoneTransform(bone_orientation, bone_position, out_transform);
}'''

if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: 右手手指根修正旋转（默认 X 轴 90°）")
