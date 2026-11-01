from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

# 1) 新增"从父骨骼累乘"的构造函数 + 弯曲轴参数
old_helper = '''vr::HmdQuaternion_t QuaternionFromAxisAngleDegrees(double degrees, double ax, double ay, double az)'''
new_helper = '''// 弯曲轴（可调，用于消除近节的扭转）：1=X 2=Y 3=Z
int g_bendAxisProximal = 1;
int g_bendAxisIntermediate = 1;
int g_bendAxisDistal = 1;

vr::HmdQuaternion_t AxisVector(int axis)
{
    switch (axis)
    {
    case 2: return { 0.0, 1.0, 0.0, 0.0 };
    case 3: return { 0.0, 0.0, 1.0, 0.0 };
    default: return { 1.0, 0.0, 0.0, 0.0 };
    }
}

// 由父骨骼朝向累乘一个单轴旋转，保证不引入扭转
void ComputeChainBone(const vr::HmdQuaternion_t& parent_orientation, double angle_rad,
                      int axis, float joint_length, vr::VRBoneTransform_t* out_transform)
{
    const vr::HmdVector3_t unit = { 1.0, 0.0, 0.0, };
    const vr::HmdVector3_t axis_vec = { AxisVector(axis).x, AxisVector(axis).y, AxisVector(axis).z };
    const double half = angle_rad * 0.5;
    const double s = std::sin(half);
    const vr::HmdQuaternion_t local = { std::cos(half), axis_vec.x * s, axis_vec.y * s, axis_vec.z * s };

    vr::HmdQuaternion_t orientation = parent_orientation * local;
    const double norm = std::sqrt(orientation.w * orientation.w + orientation.x * orientation.x
                                  + orientation.y * orientation.y + orientation.z * orientation.z);
    if (norm > 1e-9)
    {
        orientation.w /= norm; orientation.x /= norm; orientation.y /= norm; orientation.z /= norm;
    }

    const vr::HmdVector3_t position = { joint_length, 0.0f, 0.0f };
    ComputeBoneTransform(orientation, position * orientation, out_transform);
    (void)unit;
}

vr::HmdQuaternion_t QuaternionFromAxisAngleDegrees(double degrees, double ax, double ay, double az)'''
if t.count(old_helper) != 1:
    raise SystemExit("helper count=" + str(t.count(old_helper)))
t = t.replace(old_helper, new_helper, 1)

# 2) 手指链改成累乘
old_chain = '''        ComputeBoneTransform(
            HmdQuaternionFromSwingTwist(hand.fingers[finger].proximal.swing, hand.fingers[finger].proximal.twist),
            kFingerJointLengths[finger + 1][1],
            &out_transforms[start + 1]);
        ComputeBoneTransform(
            HmdQuaternionFromEulerAngles(hand.fingers[finger].intermediate.rotation, 0.0, 0.0),
            kFingerJointLengths[finger + 1][2],
            &out_transforms[start + 2]);
        ComputeBoneTransform(
            HmdQuaternionFromEulerAngles(hand.fingers[finger].distal.rotation, 0.0, 0.0),
            kFingerJointLengths[finger + 1][3],
            &out_transforms[start + 3]);
        ComputeBoneTransform(IdentityQuaternion(), kFingerJointLengths[finger + 1][4], &out_transforms[start + 4]);'''
new_chain = '''        // 近节 / 中节 / 远节：全部由父骨骼累乘单轴弯曲，避免第三关节出现扭转
        const vr::HmdQuaternion_t metacarpal_q = ToDoubleQuaternion(out_transforms[start + 0].orientation);

        const double proximal_angle = hand.fingers[finger].proximal.swing.v[1];
        ComputeChainBone(metacarpal_q, proximal_angle, g_bendAxisProximal,
                         kFingerJointLengths[finger + 1][1], &out_transforms[start + 1]);

        const vr::HmdQuaternion_t proximal_q = ToDoubleQuaternion(out_transforms[start + 1].orientation);
        ComputeChainBone(proximal_q, hand.fingers[finger].intermediate.rotation, g_bendAxisIntermediate,
                         kFingerJointLengths[finger + 1][2], &out_transforms[start + 2]);

        const vr::HmdQuaternion_t intermediate_q = ToDoubleQuaternion(out_transforms[start + 2].orientation);
        ComputeChainBone(intermediate_q, hand.fingers[finger].distal.rotation, g_bendAxisDistal,
                         kFingerJointLengths[finger + 1][3], &out_transforms[start + 3]);

        const vr::HmdQuaternion_t distal_q = ToDoubleQuaternion(out_transforms[start + 3].orientation);
        ComputeChainBone(distal_q, 0.0, g_bendAxisDistal,
                         kFingerJointLengths[finger + 1][4], &out_transforms[start + 4]);'''
if t.count(old_chain) != 1:
    raise SystemExit("chain count=" + str(t.count(old_chain)))
t = t.replace(old_chain, new_chain, 1)

p.write_text(t, encoding="utf-8")
print("patched: 手指链改为父骨累乘单轴弯曲")
