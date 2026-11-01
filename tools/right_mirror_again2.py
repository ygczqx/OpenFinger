from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

old = """        SetAuxBone(finger3_world, &out_transforms[eBone_Aux_IndexFinger + finger]);
    }

}"""
new = """        SetAuxBone(finger3_world, &out_transforms[eBone_Aux_IndexFinger + finger]);
    }

    // 右手 = 左手骨架的严格镜像（沿 X 轴）
    if (side == HandSide::Right)
    {
        for (int index = 0; index < eBone_Count; ++index)
        {
            MirrorBoneForRightHand(&out_transforms[index]);
        }
    }
}"""
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: 结尾整体镜像（第二次）")
