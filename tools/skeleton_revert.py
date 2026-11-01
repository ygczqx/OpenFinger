from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 恢复 Valve 原版：腕骨右手镜像 + 掌骨按 side 处理
rep('''    // 一律按左手参考骨架生成；右手放到最后整体镜像，
    // 保证左右手形状完全一致（之前右手单独镜像会导致手指朝向反）。
    out_transforms[eBone_Wrist].position = { -0.034038f, 0.036503f, 0.164722f, 1.0f };
    out_transforms[eBone_Wrist].orientation = { -0.055147f, -0.078608f, -0.920279f, 0.379296f };''',
'''    out_transforms[eBone_Wrist].position = { -0.034038f, 0.036503f, 0.164722f, 1.0f };
    out_transforms[eBone_Wrist].orientation = { -0.055147f, -0.078608f, -0.920279f, 0.379296f };
    if (side == HandSide::Right)
    {
        MirrorForRightHand(&out_transforms[eBone_Wrist]);
    }''',
    "恢复腕骨镜像")

rep('''    ComputeBoneTransformMetacarpal(
        HandSide::Left,
        HmdQuaternionFromSwingTwist(hand.thumb.metacarpal.swing, hand.thumb.metacarpal.twist),''',
'''    ComputeBoneTransformMetacarpal(
        side,
        HmdQuaternionFromSwingTwist(hand.thumb.metacarpal.swing, hand.thumb.metacarpal.twist),''',
    "拇指掌骨按 side")

rep('''        ComputeBoneTransformMetacarpal(
            HandSide::Left,
            HmdQuaternionFromSwingTwist(hand.fingers[finger].metacarpal.swing, hand.fingers[finger].metacarpal.twist),''',
'''        ComputeBoneTransformMetacarpal(
            side,
            HmdQuaternionFromSwingTwist(hand.fingers[finger].metacarpal.swing, hand.fingers[finger].metacarpal.twist),''',
    "四指掌骨按 side")

# 2) 去掉整体镜像
rep('''
    // 右手：把整只左手骨架镜像过去，左右形状严格一致
    if (side == HandSide::Right)
    {
        for (int index = 0; index < eBone_Count; ++index)
        {
            MirrorBoneForRightHand(&out_transforms[index]);
        }
    }
}''', '''
}''', "移除整体镜像")

p.write_text(t, encoding="utf-8")
print("done")
