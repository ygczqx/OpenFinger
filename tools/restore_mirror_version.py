from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 腕骨不单独镜像
rep('''    out_transforms[eBone_Wrist].orientation = { -0.055147f, -0.078608f, -0.920279f, 0.379296f };
    if (side == HandSide::Right)
    {
        MirrorForRightHand(&out_transforms[eBone_Wrist]);
    }''',
'''    out_transforms[eBone_Wrist].orientation = { -0.055147f, -0.078608f, -0.920279f, 0.379296f };''',
    "腕骨不镜像")

# 2) 掌骨一律左手
n1 = t.count("    ComputeBoneTransformMetacarpal(\n        side,")
t = t.replace("    ComputeBoneTransformMetacarpal(\n        side,", "    ComputeBoneTransformMetacarpal(\n        HandSide::Left,")
n2 = t.count("        ComputeBoneTransformMetacarpal(\n            side,")
t = t.replace("        ComputeBoneTransformMetacarpal(\n            side,", "        ComputeBoneTransformMetacarpal(\n            HandSide::Left,")
print("掌骨改左手:", n1, n2)

# 3) 弯曲/张开的 side 参数传左手
t = t.replace("ApplyThumbBend(&hand, bends[0], side);", "ApplyThumbBend(&hand, bends[0], HandSide::Left);")
for i, d in enumerate([70.0, 75.0, 78.0, 82.0]):
    t = t.replace(f"ApplyFingerBend(&hand.fingers[{i}], bends[{i+1}], {d}, ", f"ApplyFingerBend(&hand.fingers[{i}], bends[{i+1}], {d}, ")
t = t.replace(", 90.0, 60.0, side);", ", 90.0, 60.0, HandSide::Left);")
t = t.replace(", 95.0, 65.0, side);", ", 95.0, 65.0, HandSide::Left);")
t = t.replace(", 98.0, 70.0, side);", ", 98.0, 70.0, HandSide::Left);")
t = t.replace("ApplySplay(&hand, splays, side);", "ApplySplay(&hand, splays, HandSide::Left);")

# 4) 结尾整体镜像
old_end = """        SetAuxBone(finger3_world, &out_transforms[eBone_Aux_IndexFinger + finger]);
    }

}"""
new_end = """        SetAuxBone(finger3_world, &out_transforms[eBone_Aux_IndexFinger + finger]);
    }

    // 右手 = 左手骨架整体镜像（沿 X 轴）——这就是"手指旋转 90 度"那一版的构造
    if (side == HandSide::Right)
    {
        for (int index = 0; index < eBone_Count; ++index)
        {
            MirrorBoneForRightHand(&out_transforms[index]);
        }
    }
}"""
if t.count(old_end) != 1:
    raise SystemExit("end count=" + str(t.count(old_end)))
t = t.replace(old_end, new_end, 1)

p.write_text(t, encoding="utf-8")
print("done")
