"""Revert the claim_hand_role / yield machinery in the driver back to the original
"always claim the hand role" behaviour."""
from pathlib import Path

p = Path(__file__).resolve().parents[1] / "src" / "OpenFinger.Driver" / "driver" / "OpenFingerHandDevice.cpp"
t = p.read_text(encoding="utf-8")


def cut(old: str, new: str, label: str) -> None:
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("reverted:", label)


# 1) DetermineControllerRoleClaim: drop the claim_hand_role master switch, always claim
cut(
    """bool OpenFingerHandDevice::DetermineControllerRoleClaim(bool gloves_streaming)
{
    // 总开关：不申请手部角色时，始终以"空闲"优先级参与，角色留给真实控制器。
    if (!config_.steamvr.claim_hand_role)
    {
        return false;
    }

    if (!config_.steamvr.yield_controller_role_without_gloves)
    {
        // 旧行为：始终抢占左右手角色。
        return true;
    }
""",
    """bool OpenFingerHandDevice::DetermineControllerRoleClaim(bool gloves_streaming)
{
    // 旧行为：始终抢占左右手角色（这是历史上一只可用的行为）。
    // 说明：曾经加过 claim_hand_role / yield 让位机制，但让出角色后 PICO 手柄会占住不放、
    // 再也抢不回来，因此这里恢复为无条件抢占。
    return true;
""",
    "determine-claim",
)

# 2) constructor init: always claimed
cut(
    """    // 先按"没有手套数据"处理：SubmitCurrentState 拿到真实手套数据后会改成抢占角色。
    // claim_hand_role 关闭时永远不抢，角色留给真实控制器（真实手柄按键/摇杆可原生使用）。
    controller_role_claimed_ = config_.steamvr.claim_hand_role
        && !config_.steamvr.yield_controller_role_without_gloves;
""",
    """    // 旧行为：启动时即按"抢占左右手角色"处理。
    controller_role_claimed_ = true;
""",
    "init-claim",
)

# 3) drop the periodic re-assertion block (it was only for fighting PICO for the role)
start = t.find("    // 每 2 秒重申一次手部角色选择优先级。")
if start >= 0:
    marker = "        }\n    }\n"
    end = t.find(marker, start)
    if end < 0:
        raise SystemExit("reassert block end not found")
    t = t[:start] + t[end + len(marker):]
    print("reverted: periodic re-assertion")

p.write_text(t, encoding="utf-8")
print("done")
