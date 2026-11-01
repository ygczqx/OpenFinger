from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")
old = """void SetRightThumbRootCorrectionForDebug(float x_deg, float y_deg, float z_deg)"""
new = """void SetBendAxesForDebug(int proximal, int intermediate, int distal)
{
    g_bendAxisProximal = proximal;
    g_bendAxisIntermediate = intermediate;
    g_bendAxisDistal = distal;
}

void SetRightThumbRootCorrectionForDebug(float x_deg, float y_deg, float z_deg)"""
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: SetBendAxesForDebug")
