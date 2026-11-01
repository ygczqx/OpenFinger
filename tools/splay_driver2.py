from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/OpenFingerHandDevice.cpp")
t = p.read_text(encoding="utf-8")

old = """    std::array<float, kFingerCount> effective_bends = bends;"""
new = """    std::array<float, kFingerCount> effective_splays {};
    for (std::size_t index = 0; index < kFingerCount; ++index)
    {
        effective_splays[index] = static_cast<float>(hand_state.splay[index]);
    }

    std::array<float, kFingerCount> effective_bends = bends;"""
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: effective_splays")
