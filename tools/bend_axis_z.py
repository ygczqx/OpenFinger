from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")
old = """int g_bendAxisProximal = 1;
int g_bendAxisIntermediate = 1;
int g_bendAxisDistal = 1;"""
new = """// 实测：绕 Z 轴弯曲时第三关节无扭转且弯曲幅度正常（X/Y 轴只产生扭转/微动）
int g_bendAxisProximal = 3;
int g_bendAxisIntermediate = 3;
int g_bendAxisDistal = 3;"""
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: 弯曲轴默认 Z")
