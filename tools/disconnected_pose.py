from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/OpenFingerHandDevice.cpp")
t = p.read_text(encoding="utf-8")
old = '''    if (runtime_receiver_ != nullptr)
    {
        RuntimeFrame frame;
        if (runtime_receiver_->CopyLatestFrame(&frame)
            && runtime_receiver_->IsLatestFrameFresh(runtime_frame_fresh_for))
        {
'''
new = '''    if (runtime_receiver_ != nullptr)
    {
        RuntimeFrame frame;
        const bool has_frame = runtime_receiver_->CopyLatestFrame(&frame);
        const bool frame_fresh = has_frame && runtime_receiver_->IsLatestFrameFresh(runtime_frame_fresh_for);
        if (!frame_fresh)
        {
            // 没有任何运行时数据（GUI 没跑，或这台设备从未被 GUI 报告为已连接）：
            // 直接上报"未连接"，让 SteamVR 显示"未检测到控制器"，
            // 而不是用回退姿态假装在线。
            pose.result = vr::TrackingResult_Uninitialized;
            pose.poseIsValid = false;
            pose.deviceIsConnected = false;
            pose.qWorldFromDriverRotation = { 1.0, 0.0, 0.0, 0.0 };
            pose.qDriverFromHeadRotation = { 1.0, 0.0, 0.0, 0.0 };
            pose.qRotation = { 1.0, 0.0, 0.0, 0.0 };
            return pose;
        }

        {
'''
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: disconnected pose when no runtime data")
