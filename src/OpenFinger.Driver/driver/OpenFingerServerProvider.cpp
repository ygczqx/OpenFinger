#include "driver/OpenFingerServerProvider.h"

#include "driver/DriverLog.h"

#include <chrono>

namespace openfinger
{

vr::EVRInitError OpenFingerServerProvider::Init(vr::IVRDriverContext* driver_context)
{
    VR_INIT_SERVER_DRIVER_CONTEXT(driver_context);
    DriverLog("OpenFingerServerProvider::Init");

    std::string error;
    if (!config_store_.LoadOrCreate(&error))
    {
        DriverLog("OpenFinger config load failed: %s", error.c_str());
        VR_CLEANUP_SERVER_DRIVER_CONTEXT();
        return vr::VRInitError_Driver_Failed;
    }

    if (!runtime_receiver_.Start(config_store_.config(), &error))
    {
        DriverLog("OpenFinger runtime receiver start failed: %s", error.c_str());
        VR_CLEANUP_SERVER_DRIVER_CONTEXT();
        return vr::VRInitError_Driver_Failed;
    }

    if (!controller_receiver_.Start(static_cast<std::uint16_t>(config_store_.config().controller_bridge.udp_port), &error))
    {
        DriverLog("OpenFinger controller bridge receiver start failed: %s", error.c_str());
        runtime_receiver_.Stop();
        VR_CLEANUP_SERVER_DRIVER_CONTEXT();
        return vr::VRInitError_Driver_Failed;
    }

    left_hand_ = std::make_unique<OpenFingerHandDevice>(
        HandSide::Left,
        config_store_.config(),
        &runtime_receiver_,
        &controller_receiver_);
    right_hand_ = std::make_unique<OpenFingerHandDevice>(
        HandSide::Right,
        config_store_.config(),
        &runtime_receiver_,
        &controller_receiver_);

    // 注意：这里刻意不调用 TrackedDeviceAdded。
    // 设备要等 GUI 真正连上（runtime 帧里 present=1）后，由 RunFrame 延迟注册。
    // 结果：SteamVR 启动时不再平白多出两只没有数据的 OpenFinger 控制器。

    DriverLog(
        "OpenFinger provider listening for runtime on UDP %d and controller bridge on UDP %d",
        config_store_.config().runtime.local_runtime_udp_port,
        config_store_.config().controller_bridge.udp_port);
    return vr::VRInitError_None;
}

void OpenFingerServerProvider::Cleanup()
{
    DriverLog("OpenFingerServerProvider::Cleanup");
    left_hand_.reset();
    right_hand_.reset();
    controller_receiver_.Stop();
    runtime_receiver_.Stop();
    VR_CLEANUP_SERVER_DRIVER_CONTEXT();
}

const char* const* OpenFingerServerProvider::GetInterfaceVersions()
{
    return vr::k_InterfaceVersions;
}

void OpenFingerServerProvider::RunFrame()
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

bool OpenFingerServerProvider::ShouldBlockStandbyMode()
{
    return false;
}

void OpenFingerServerProvider::EnterStandby()
{
}

void OpenFingerServerProvider::LeaveStandby()
{
}

} // namespace openfinger
