from pathlib import Path

# --- header: 记录是否已注册 ---
h = Path("src/OpenFinger.Driver/driver/OpenFingerServerProvider.h")
t = h.read_text(encoding="utf-8")
anchor = "    std::unique_ptr<OpenFingerHandDevice> left_hand_;\n"
if t.count(anchor) != 1:
    raise SystemExit("h anchor count=" + str(t.count(anchor)))
t = t.replace(anchor,
    "    // 只有 GUI 报告该手已连接（runtime 帧 present=1）后才注册设备；\n"
    "    // 避免 SteamVR 一启动就多出两只空的 OpenFinger 控制器。\n"
    "    bool left_added_ { false };\n"
    "    bool right_added_ { false };\n\n" + anchor, 1)
h.write_text(t, encoding="utf-8")
print("patched: header (left_added_/right_added_)")

# --- cpp: Init 不注册，RunFrame 按需注册 ---
c = Path("src/OpenFinger.Driver/driver/OpenFingerServerProvider.cpp")
t = c.read_text(encoding="utf-8")

old_init = '''    const bool added_left = vr::VRServerDriverHost()->TrackedDeviceAdded(
        left_hand_->serial_number().c_str(),
        vr::TrackedDeviceClass_Controller,
        left_hand_.get());
    const bool added_right = vr::VRServerDriverHost()->TrackedDeviceAdded(
        right_hand_->serial_number().c_str(),
        vr::TrackedDeviceClass_Controller,
        right_hand_.get());

    if (!added_left || !added_right)
    {
        DriverLog("TrackedDeviceAdded failed for OpenFinger hands");
        left_hand_.reset();
        right_hand_.reset();
        controller_receiver_.Stop();
        runtime_receiver_.Stop();
        VR_CLEANUP_SERVER_DRIVER_CONTEXT();
        return vr::VRInitError_Driver_Failed;
    }

'''
new_init = '''    // 注意：这里刻意不调用 TrackedDeviceAdded。
    // 设备要等 GUI 真正连上（runtime 帧里 present=1）后，由 RunFrame 延迟注册。
    // 结果：SteamVR 启动时不再平白多出两只没有数据的 OpenFinger 控制器。

'''
if t.count(old_init) != 1:
    raise SystemExit("init block count=" + str(t.count(old_init)))
t = t.replace(old_init, new_init, 1)

old_run = '''void OpenFingerServerProvider::RunFrame()
{
}
'''
new_run = '''void OpenFingerServerProvider::RunFrame()
{
    // 按需注册：只要某只手在 GUI 里显示为已连接（present=1 且数据新鲜），
    // 就把对应设备注册进 SteamVR；已经注册过的不再重复注册。
    if (left_added_ && right_added_)
    {
        return;
    }

    RuntimeFrame frame;
    const bool has_frame = runtime_receiver_.CopyLatestFrame(&frame);
    const bool fresh = has_frame
        && runtime_receiver_.IsLatestFrameFresh(std::chrono::milliseconds(500));

    if (!fresh)
    {
        return;
    }

    if (!left_added_ && frame.left.present && left_hand_ != nullptr)
    {
        left_added_ = vr::VRServerDriverHost()->TrackedDeviceAdded(
            left_hand_->serial_number().c_str(),
            vr::TrackedDeviceClass_Controller,
            left_hand_.get());
        DriverLog("OpenFinger left hand registered (connected in GUI)");
    }

    if (!right_added_ && frame.right.present && right_hand_ != nullptr)
    {
        right_added_ = vr::VRServerDriverHost()->TrackedDeviceAdded(
            right_hand_->serial_number().c_str(),
            vr::TrackedDeviceClass_Controller,
            right_hand_.get());
        DriverLog("OpenFinger right hand registered (connected in GUI)");
    }
}
'''
if t.count(old_run) != 1:
    raise SystemExit("runframe count=" + str(t.count(old_run)))
t = t.replace(old_run, new_run, 1)

if "#include <chrono>" not in t:
    t = t.replace('#include "driver/DriverLog.h"', '#include "driver/DriverLog.h"\n\n#include <chrono>', 1)

c.write_text(t, encoding="utf-8")
print("patched: cpp (deferred registration)")
