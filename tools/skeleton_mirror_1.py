from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 整只手的镜像函数
rep('''void MirrorForRightHand(vr::VRBoneTransform_t* wrist_transform)''',
'''// 右手 = 左手骨架整体镜像（沿 X 轴翻转）
void MirrorBoneForRightHand(vr::VRBoneTransform_t* bone)
{
    bone->position.v[0] *= -1.0f;
    bone->orientation.y *= -1.0f;
    bone->orientation.z *= -1.0f;
}

void MirrorForRightHand(vr::VRBoneTransform_t* wrist_transform)''',
    "镜像函数")

# 2) 骨架一律按左手生成
rep('''    out_transforms[eBone_Wrist].position = { -0.034038f, 0.036503f, 0.164722f, 1.0f };
    out_transforms[eBone_Wrist].orientation = { -0.055147f, -0.078608f, -0.920279f, 0.379296f };
    if (side == HandSide::Right)
    {
        MirrorForRightHand(&out_transforms[eBone_Wrist]);
    }''',
'''    // 一律按左手参考骨架生成；右手放到最后整体镜像，
    // 保证左右手形状完全一致（之前右手单独镜像会导致手指朝向反）。
    out_transforms[eBone_Wrist].position = { -0.034038f, 0.036503f, 0.164722f, 1.0f };
    out_transforms[eBone_Wrist].orientation = { -0.055147f, -0.078608f, -0.920279f, 0.379296f };''',
    "一律左手生成")

rep('''    ComputeBoneTransformMetacarpal(
        side,
        HmdQuaternionFromSwingTwist(hand.thumb.metacarpal.swing, hand.thumb.metacarpal.twist),''',
'''    ComputeBoneTransformMetacarpal(
        HandSide::Left,
        HmdQuaternionFromSwingTwist(hand.thumb.metacarpal.swing, hand.thumb.metacarpal.twist),''',
    "拇指掌骨用左手")

rep('''        ComputeBoneTransformMetacarpal(
            side,
            HmdQuaternionFromSwingTwist(hand.fingers[finger].metacarpal.swing, hand.fingers[finger].metacarpal.twist),''',
'''        ComputeBoneTransformMetacarpal(
            HandSide::Left,
            HmdQuaternionFromSwingTwist(hand.fingers[finger].metacarpal.swing, hand.fingers[finger].metacarpal.twist),''',
    "四指掌骨用左手")

p.write_text(t, encoding="utf-8")
print("done 1/2")
