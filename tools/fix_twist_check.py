from pathlib import Path
p = Path("tools/twist_check.cpp")
t = p.read_text(encoding="utf-8")
t = t.replace("namespace openfinger { extern int g_bendAxisProximal; extern int g_bendAxisIntermediate; extern int g_bendAxisDistal; }",
              "namespace openfinger { void SetBendAxesForDebug(int p, int i, int d); }")
t = t.replace("g_bendAxisProximal = g_bendAxisIntermediate = g_bendAxisDistal = axis;",
              "SetBendAxesForDebug(axis, axis, axis);")
p.write_text(t, encoding="utf-8")
print("patched: twist_check 用 setter")
