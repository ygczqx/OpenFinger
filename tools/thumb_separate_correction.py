from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 拇指单独修正参数 + 函数签名加 is_thumb
rep('''float g_rightFingerRootCorrectionDegX = 90.0f;
float g_rightFingerRootCorrectionDegY = 0.0f;
float g_rightFingerRootCorrectionDegZ = 0.0f;''',
'''// 四指（食指~小指）：实测绕 Y 轴 45° 后正好朝前
float g_rightFingerRootCorrectionDegX = 0.0f;
float g_rightFingerRootCorrectionDegY = 45.0f;
float g_rightFingerRootCorrectionDegZ = 0.0f;

// 拇指单独一组（掌骨 twist 70°，方向差很多）
float g_rightThumbRootCorrectionDegX = 0.0f;
float g_rightThumbRootCorrectionDegY = 0.0f;
float g_rightThumbRootCorrectionDegZ = 0.0f;''',
    "两组参数")

rep('''void ComputeBoneTransformMetacarpal(
    HandSide side,
    const vr::HmdQuaternion_t& orientation,
    float joint_length,
    vr::VRBoneTransform_t* out_transform)''',
'''void ComputeBoneTransformMetacarpal(
    HandSide side,
    const vr::HmdQuaternion_t& orientation,
    float joint_length,
    bool is_thumb,
    vr::VRBoneTransform_t* out_transform)''',
    "签名加 is_thumb")

rep('''        // 右手手指根的额外修正旋转（绕本地 X / Y / Z）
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
        }''',
'''        // 右手手指根的额外修正旋转（拇指与四指分别一套参数）
        const float cx = is_thumb ? g_rightThumbRootCorrectionDegX : g_rightFingerRootCorrectionDegX;
        const float cy = is_thumb ? g_rightThumbRootCorrectionDegY : g_rightFingerRootCorrectionDegY;
        const float cz = is_thumb ? g_rightThumbRootCorrectionDegZ : g_rightFingerRootCorrectionDegZ;
        if (cx != 0.0f)
        {
            bone_orientation = bone_orientation * QuaternionFromAxisAngleDegrees(cx, 1.0, 0.0, 0.0);
        }
        if (cy != 0.0f)
        {
            bone_orientation = bone_orientation * QuaternionFromAxisAngleDegrees(cy, 0.0, 1.0, 0.0);
        }
        if (cz != 0.0f)
        {
            bone_orientation = bone_orientation * QuaternionFromAxisAngleDegrees(cz, 0.0, 0.0, 1.0);
        }''',
    "按拇指/四指选择参数")

# 2) 调用处传 is_thumb
rep('''        HmdQuaternionFromSwingTwist(hand.thumb.metacarpal.swing, hand.thumb.metacarpal.twist),
        kFingerJointLengths[0][0],''',
'''        HmdQuaternionFromSwingTwist(hand.thumb.metacarpal.swing, hand.thumb.metacarpal.twist),
        kFingerJointLengths[0][0],
        true,''',
    "拇指调用传 true")

rep('''            HmdQuaternionFromSwingTwist(hand.fingers[finger].metacarpal.swing, hand.fingers[finger].metacarpal.twist),
            kFingerJointLengths[finger + 1][0],''',
'''            HmdQuaternionFromSwingTwist(hand.fingers[finger].metacarpal.swing, hand.fingers[finger].metacarpal.twist),
            kFingerJointLengths[finger + 1][0],
            false,''',
    "四指调用传 false")

# 3) 调试 setter 支持拇指
rep('''void SetRightFingerRootCorrectionForDebug(float x_deg, float y_deg, float z_deg)
{
    g_rightFingerRootCorrectionDegX = x_deg;
    g_rightFingerRootCorrectionDegY = y_deg;
    g_rightFingerRootCorrectionDegZ = z_deg;
}''',
'''void SetRightFingerRootCorrectionForDebug(float x_deg, float y_deg, float z_deg)
{
    g_rightFingerRootCorrectionDegX = x_deg;
    g_rightFingerRootCorrectionDegY = y_deg;
    g_rightFingerRootCorrectionDegZ = z_deg;
}

void SetRightThumbRootCorrectionForDebug(float x_deg, float y_deg, float z_deg)
{
    g_rightThumbRootCorrectionDegX = x_deg;
    g_rightThumbRootCorrectionDegY = y_deg;
    g_rightThumbRootCorrectionDegZ = z_deg;
}''',
    "拇指 setter")

p.write_text(t, encoding="utf-8")
print("done")
