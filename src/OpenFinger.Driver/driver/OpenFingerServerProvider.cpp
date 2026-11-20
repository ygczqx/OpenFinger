#include "driver/OpenFingerServerProvider.h"

#include "driver/DriverLog.h"

#include <chrono>
#include <filesystem>
#include <fstream>
#include <iterator>
#include <windows.h>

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
    // 配置热加载放在这里：SteamVR 每帧都会调用 RunFrame，即使两只手都因为
    // 手柄模式被 Deactivate，这个入口也不会中断，切回手套模式能立刻生效。
    ReloadConfigIfChanged();

    // 按需注册：只要某只手在 GUI 里显示为已连接（present=1 且数据新鲜），
    // 就把对应设备注册进 SteamVR。
    //
    // 注意：不能只看 left_added_/right_added_。手柄模式下驱动上报未连接，
    // SteamVR 会 Deactivate 设备，但 added_ 仍是 true；切回手套时必须重新注册，
    // 所以这里同时检查设备是否还活着。
    if (left_added_ && left_hand_ != nullptr && !left_hand_->is_active())
    {
        left_added_ = false;
    }

    if (right_added_ && right_hand_ != nullptr && !right_hand_->is_active())
    {
        right_added_ = false;
    }

    // 手柄模式下不要注册设备：GetPose() 会报未连接，SteamVR 立刻又把它摘掉，
    // 这里再注册就会变成"注册 → 摘掉 → 注册"的死循环。
    if (!config_store_.config().steamvr.claim_hand_role)
    {
        return;
    }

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

void OpenFingerServerProvider::ReloadConfigIfChanged()
{
    // 500 ms 检查一次，和原来设备侧的节奏一致：点按钮到驱动生效不超过半秒。
    constexpr std::uint64_t kCheckIntervalMs = 500;
    const std::uint64_t now = GetTickCount64();
    if (last_config_check_ms_ != 0 && (now - last_config_check_ms_) < kCheckIntervalMs)
    {
        return;
    }
    last_config_check_ms_ = now;

    std::error_code ec;
    const auto write_time = std::filesystem::last_write_time(config_store_.path(), ec);
    if (ec)
    {
        return;
    }

    // Windows 的"文件隧道"会让 15 秒内同名重写的文件保留旧时间戳，
    // 所以除了 mtime 还比对内容。
    std::string content;
    {
        std::ifstream input(config_store_.path(), std::ios::binary);
        if (!input)
        {
            return;
        }

        content.assign(std::istreambuf_iterator<char>(input), std::istreambuf_iterator<char>());
    }

    if (content.empty() || content == last_config_content_)
    {
        return;
    }

    last_config_content_ = content;

    std::string error;
    if (!config_store_.LoadOrCreate(&error))
    {
        DriverLog("OpenFinger config reload failed: %s", error.c_str());
        return;
    }

    if (left_hand_ != nullptr)
    {
        left_hand_->ApplySteamVrConfig(config_store_.config().steamvr);
    }

    if (right_hand_ != nullptr)
    {
        right_hand_->ApplySteamVrConfig(config_store_.config().steamvr);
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
