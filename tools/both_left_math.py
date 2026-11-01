from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

# 右手也用左手算法（不引入 Valve 右手 magic，避免混合后距离失真）
n1 = t.count("    ComputeBoneTransformMetacarpal(\n        side,")
t = t.replace("    ComputeBoneTransformMetacarpal(\n        side,", "    ComputeBoneTransformMetacarpal(\n        HandSide::Left,")
n2 = t.count("        ComputeBoneTransformMetacarpal(\n            side,")
t = t.replace("        ComputeBoneTransformMetacarpal(\n            side,", "        ComputeBoneTransformMetacarpal(\n            HandSide::Left,")
p.write_text(t, encoding="utf-8")
print("patched: 掌骨用左手算法 (", n1, n2, ")")
