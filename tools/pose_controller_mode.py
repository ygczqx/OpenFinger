from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/OpenFingerHandDevice.cpp")
t = p.read_text(encoding="utf-8")
old = '''vr::DriverPose_t OpenFingerHandDevice::GetPose()
{
    vr::DriverPose_t pose {};
    ControllerPoseOffset pose_offset;
'''
new = '''vr::DriverPose_t OpenFingerHandDevice::GetPose()
{
    vr::DriverPose_t pose {};
    ControllerPoseOffset pose_offset;

    // 手柄模式（claim_hand_role=false）：主动上报"未连接"，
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
    }
'''
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: pose disconnected in controller mode")
