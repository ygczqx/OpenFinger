from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")
n1 = t.count("    ComputeBoneTransformMetacarpal(\n        HandSide::Left,")
t = t.replace("    ComputeBoneTransformMetacarpal(\n        HandSide::Left,", "    ComputeBoneTransformMetacarpal(\n        side,")
n2 = t.count("        ComputeBoneTransformMetacarpal(\n            HandSide::Left,")
t = t.replace("        ComputeBoneTransformMetacarpal(\n            HandSide::Left,", "        ComputeBoneTransformMetacarpal(\n            side,")
p.write_text(t, encoding="utf-8")
print("patched: 掌骨调用改回 side (", n1, n2, ")")
