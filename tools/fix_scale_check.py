from pathlib import Path
p = Path("tools/scale_check.cpp")
t = p.read_text(encoding="utf-8")
t = t.replace("static double DetOfQuaternion(const vr::HmdQuaternion_t& q)",
              "static double DetOfQuaternion(const vr::HmdQuaternionf_t& q)")
t = t.replace("static double Norm(const vr::HmdQuaternion_t& q)",
              "static double Norm(const vr::HmdQuaternionf_t& q)")
p.write_text(t, encoding="utf-8")
print("patched: 类型改为 float 版")
