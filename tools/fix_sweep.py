from pathlib import Path
p = Path("tools/sweep_root_fix.cpp")
t = p.read_text(encoding="utf-8")
t = t.replace("namespace openfinger { extern float g_rightFingerRootCorrectionDegX; extern float g_rightFingerRootCorrectionDegY; extern float g_rightFingerRootCorrectionDegZ; }",
              "namespace openfinger { void SetRightFingerRootCorrectionForDebug(float x, float y, float z); }")
t = t.replace("g_rightFingerRootCorrectionDegX = (float)deg;",
              "SetRightFingerRootCorrectionForDebug((float)deg, 0.0f, 0.0f);")
p.write_text(t, encoding="utf-8")
print("patched: sweep 用 setter")
