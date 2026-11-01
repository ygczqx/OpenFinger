from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 腕骨不再单独镜像（改为整体镜像时处理）
rep('''    out_transforms[eBone_Wrist].orientation = { -0.055147f, -0.078608f, -0.920279f, 0.379296f };
    if (side == HandSide::Right)
    {
        MirrorForRightHand(&out_transforms[eBone_Wrist]);
    }''',
'''    out_transforms[eBone_Wrist].orientation = { -0.055147f, -0.078608f, -0.920279f, 0.379296f };''',
    "腕骨不单独镜像")

# 2) 两端数学一律按左手（side 只用来决定"最后是否镜像"）
rep('''    ApplyThumbBend(&hand, bends[0], side);
    ApplyFingerBend(&hand.fingers[0], bends[1], 70.0, 90.0, 60.0, side);
    ApplyFingerBend(&hand.fingers[1], bends[2], 75.0, 95.0, 65.0, side);
    ApplyFingerBend(&hand.fingers[2], bends[3], 78.0, 95.0, 65.0, side);
    ApplyFingerBend(&hand.fingers[3], bends[4], 82.0, 98.0, 70.0, side);''',
'''    // 一律按左手生成；右手最后整体镜像（这样右手就是左手的严格镜像手）
    ApplyThumbBend(&hand, bends[0], HandSide::Left);
    ApplyFingerBend(&hand.fingers[0], bends[1], 70.0, 90.0, 60.0, HandSide::Left);
    ApplyFingerBend(&hand.fingers[1], bends[2], 75.0, 95.0, 65.0, HandSide::Left);
    ApplyFingerBend(&hand.fingers[2], bends[3], 78.0, 95.0, 65.0, HandSide::Left);
    ApplyFingerBend(&hand.fingers[3], bends[4], 82.0, 98.0, 70.0, HandSide::Left);''',
    "弯曲固定左手")

rep("    ApplySplay(&hand, splays, side);", "    ApplySplay(&hand, splays, HandSide::Left);", "张开固定左手")

# 3) 结尾：右手整体镜像
rep('''        SetAuxBone(finger3_world, &out_transforms[eBone_Aux_IndexFinger + finger]);
    }
}''',
'''        SetAuxBone(finger3_world, &out_transforms[eBone_Aux_IndexFinger + finger]);
    }

    if (side == HandSide::Right)
    {
        for (int index = 0; index < eBone_Count; ++index)
        {
            MirrorBoneForRightHand(&out_transforms[index]);
        }
    }
}''', "结尾整体镜像")

p.write_text(t, encoding="utf-8")
print("done")
