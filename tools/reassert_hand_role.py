"""Re-assert the hand-selection priority periodically.

Root cause found in the SteamVR log:
  14:20:48.616  openfinger: right claimed left/right hand role
  14:20:49.364  Driver 'pico' started activation of PICO_CONTROLLER_LEFT/RIGHT
SteamVR re-runs hand selection when the PICO controllers activate ~0.7s later and hands
the role to them; our driver only wrote the priority once and never re-applied it.
"""
from pathlib import Path

p = Path(__file__).resolve().parents[1] / "src" / "OpenFinger.Driver" / "driver" / "OpenFingerHandDevice.cpp"
t = p.read_text(encoding="utf-8")

anchor = "    ReloadSteamVrConfigIfChanged();\n"
if t.count(anchor) != 1:
    raise SystemExit(f"anchor count={t.count(anchor)}")

block = anchor + """
    // 每 2 秒重申一次手部角色选择优先级。
    // PICO 手柄比我们晚激活，SteamVR 在它激活时会重新分配左右手角色；
    // 之前只在状态变化时写一次优先级，于是角色被 PICO 手柄抢走且再也不会要回来。
    // 这里把值加一个 0/1 的抖动，确保每次都是一个"真实的属性变化"，能触发重新评估。
    {
        static std::uint64_t last_role_reassert_ms = 0;
        static int reassert_tick = 0;
        const std::uint64_t now_ms = GetTickCount64();
        if (property_container_ != vr::k_ulInvalidPropertyContainer
            && (now_ms - last_role_reassert_ms) >= 2000)
        {
            last_role_reassert_ms = now_ms;
            reassert_tick ^= 1;
            const int base = controller_role_claimed_
                ? kOpenFingerHandSelectionPriority
                : kOpenFingerIdleHandSelectionPriority;
            vr::VRProperties()->SetInt32Property(
                property_container_,
                vr::Prop_ControllerHandSelectionPriority_Int32,
                base + reassert_tick);
        }
    }
"""
p.write_text(t.replace(anchor, block, 1), encoding="utf-8")
print("role priority re-assertion added")
