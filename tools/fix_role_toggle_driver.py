from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/OpenFingerHandDevice.cpp")
t = p.read_text(encoding="utf-8")

old = """    // 手柄模式（claim_hand_role=false）：主动上报"未连接"，
    // 让 SteamVR 断开这台设备、显示"未检测到控制器"；
    // 配置会被热重载（约 500ms），切回手套模式后立即恢复。
    if (!config_.steamvr.claim_hand_role)
    {
        pose.result = vr::TrackingResult_Uninitialized;
        pose.poseIsValid = false;
        pose.deviceIsConnected = false;
        pose.qWorldFromDriverRotation = { 1.0, 0.0, 0.0, 0.0 };
        pose.qDriverFromHeadRotation = { 1.0, 0.0, 0.0, 0.0 };
        pose.qRotation = { 1.0, 0.0, 0.0, 0.0 };
        return pose;
    }"""

new = """    // 手柄模式（claim_hand_role=false）：设备保持"已连接"，但不上报有效姿态，
    // 手部角色选择优先级降到空闲，让真实控制器拿走左右手。
    //
    // 重要：以前这里上报 deviceIsConnected=false，SteamVR 会直接 Deactivate 这台设备，
    // 更新线程随之退出 -> 之后再也读不到配置热重载，切回手套模式必须重启 SteamVR（表现为"切换失效"）。
    // 现在保持连接状态，热重载才能把设备重新拉回手套模式。
    if (!config_.steamvr.claim_hand_role)
    {
        pose.result = vr::TrackingResult_Running_OutOfRange;
        pose.poseIsValid = false;
        pose.deviceIsConnected = true;
        pose.qWorldFromDriverRotation = { 1.0, 0.0, 0.0, 0.0 };
        pose.qDriverFromHeadRotation = { 1.0, 0.0, 0.0, 0.0 };
        pose.qRotation = { 1.0, 0.0, 0.0, 0.0 };
        return pose;
    }"""

if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: 手柄模式不再上报断开（保留热重载能力）")
