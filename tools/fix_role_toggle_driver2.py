from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/OpenFingerHandDevice.cpp")
t = p.read_text(encoding="utf-8")

old = """    if (!config_.steamvr.claim_hand_role)
    {
        pose.result = vr::TrackingResult_Running_OutOfRange;
        pose.poseIsValid = false;
        pose.deviceIsConnected = true;
        pose.qWorldFromDriverRotation = { 1.0, 0.0, 0.0, 0.0 };
        pose.qDriverFromHeadRotation = { 1.0, 0.0, 0.0, 0.0 };
        pose.qRotation = { 1.0, 0.0, 0.0, 0.0 };
        return pose;
    }"""

new = """    // 注意姿态必须是"有效且已连接"：SteamVR 只有在这种状态下才会 Activate 设备、
    // 持续调用 SubmitCurrentState，热重载才有机会读到配置把设备切回手套模式。
    // 手柄模式完全靠 UpdateControllerRolePriority 把角色优先级降到"空闲"，
    // 让真实控制器拿走左右手；不会再像以前那样上报 deviceIsConnected=false 导致设备被 Deactivate。
    if (!config_.steamvr.claim_hand_role)
    {
        pose.poseTimeOffset = 0.0;
        pose.qWorldFromDriverRotation = { 1.0, 0.0, 0.0, 0.0 };
        pose.qDriverFromHeadRotation = { 1.0, 0.0, 0.0, 0.0 };
        pose.qRotation = { 1.0, 0.0, 0.0, 0.0 };
        pose.vecPosition[0] = 0.0;
        pose.vecPosition[1] = 1.2;
        pose.vecPosition[2] = 0.3;
        pose.poseIsValid = true;
        pose.deviceIsConnected = true;
        pose.result = vr::TrackingResult_Running_OK;
        return pose;
    }"""

if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)

# 手柄模式下不再上报手指输入/骨骼（避免仍驱动 avatar 手指）
old2 = """    UpdateControllerRolePriority(use_frame && hand_state.present && !hand_state.stale);"""
new2 = """    UpdateControllerRolePriority(use_frame && hand_state.present && !hand_state.stale);

    // 手柄模式：不上报手指/骨骼输入，角色交给真实控制器
    if (!config_.steamvr.claim_hand_role)
    {
        return;
    }"""
if t.count(old2) != 1:
    raise SystemExit("count2=" + str(t.count(old2)))
t = t.replace(old2, new2, 1)

p.write_text(t, encoding="utf-8")
print("patched: 手柄模式保持有效姿态 + 不提交输入")
