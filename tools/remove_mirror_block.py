from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

old = """
    // 右手 = 左手骨架的严格镜像（沿 X 轴）
    if (side == HandSide::Right)
    {
        for (int index = 0; index < eBone_Count; ++index)
        {
            MirrorBoneForRightHand(&out_transforms[index]);
        }
    }
"""
n = t.count(old)
print("镜像块数量:", n)
if n >= 1:
    t = t.replace(old, "")
    p.write_text(t, encoding="utf-8")
    print("已删除整体镜像块")
else:
    print("未找到镜像块，检查其它写法")
