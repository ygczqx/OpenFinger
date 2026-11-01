from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/OpenFingerHandDevice.cpp")
t = p.read_text(encoding="utf-8")
old = '''    if (!config_.steamvr.yield_controller_role_without_gloves)
    {
        // 旧行为：始终抢占左右手角色。
        return true;
    }

    const std::uint64_t now = GetTickCount64();
'''
new = '''    // 方案 A：角色完全跟随"设备是否连上"。
    // 有实时数据（present=1 且不 stale）才抢占；设备断开后自动降为"空闲"优先级，
    // 把左右手让回真实控制器，但不会 OptOut，所以重新连上后还能再抢回来。
    const std::uint64_t now = GetTickCount64();
'''
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: presence-driven role claim")
