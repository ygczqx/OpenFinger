from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 恢复 Valve 右手分支（掌骨按 side）——它输出的是真正的右手，不是反射
rep('''    // 右手骨骼完全由左手算法生成：这里固定用 Left，不再走右手专属分支
    ComputeBoneTransformMetacarpal(
        HandSide::Left,''',
'''    ComputeBoneTransformMetacarpal(
        side,''',
    "拇指掌骨恢复 side")

rep('''        ComputeBoneTransformMetacarpal(
            HandSide::Left,
            HmdQuaternionFromSwingTwist(hand.fingers[finger].metacarpal.swing, hand.fingers[finger].metacarpal.twist),''',
'''        ComputeBoneTransformMetacarpal(
            side,
            HmdQuaternionFromSwingTwist(hand.fingers[finger].metacarpal.swing, hand.fingers[finger].metacarpal.twist),''',
    "四指掌骨恢复 side")

p.write_text(t, encoding="utf-8")
print("done")
