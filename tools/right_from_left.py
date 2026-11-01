from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 掌骨一律用左手算法（删除右手专属的 magic 分支）
rep('''    ComputeBoneTransformMetacarpal(
        side,
        HmdQuaternionFromSwingTwist(hand.thumb.metacarpal.swing, hand.thumb.metacarpal.twist),''',
'''    // 右手骨骼完全由左手算法生成：这里固定用 Left，不再走右手专属分支
    ComputeBoneTransformMetacarpal(
        HandSide::Left,
        HmdQuaternionFromSwingTwist(hand.thumb.metacarpal.swing, hand.thumb.metacarpal.twist),''',
    "拇指掌骨固定左手")

rep('''        ComputeBoneTransformMetacarpal(
            side,
            HmdQuaternionFromSwingTwist(hand.fingers[finger].metacarpal.swing, hand.fingers[finger].metacarpal.twist),''',
'''        ComputeBoneTransformMetacarpal(
            HandSide::Left,
            HmdQuaternionFromSwingTwist(hand.fingers[finger].metacarpal.swing, hand.fingers[finger].metacarpal.twist),''',
    "四指掌骨固定左手")

p.write_text(t, encoding="utf-8")
print("done")
