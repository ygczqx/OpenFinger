#pragma once

#include "common/Config.h"
#include "common/ControllerBridgeReceiver.h"
#include "common/RuntimeFrameReceiver.h"
#include "driver/HandSkeleton.h"

#include <array>
#include <atomic>
#include <cstdint>
#include <filesystem>
#include <string>
#include <thread>

#include "openvr_driver.h"

namespace openfinger
{

class OpenFingerHandDevice : public vr::ITrackedDeviceServerDriver
{
public:
    OpenFingerHandDevice(
        HandSide side,
        const AppConfig& config,
        RuntimeFrameReceiver* runtime_receiver,
        ControllerBridgeReceiver* controller_receiver);
    ~OpenFingerHandDevice();

    vr::EVRInitError Activate(uint32_t object_id) override;
    void Deactivate() override;
    void EnterStandby() override;
    void* GetComponent(const char* component_name_and_version) override;
    void DebugRequest(const char* request, char* response_buffer, uint32_t response_buffer_size) override;
    vr::DriverPose_t GetPose() override;

    const std::string& serial_number() const;
    HandSide side() const;

    // 配置热加载由 OpenFingerServerProvider::RunFrame() 驱动：它每帧都会被 SteamVR 调用，
    // 即使本设备因手柄模式被 Deactivate 也不会中断，所以模式切换在两种状态下都能生效。
    void ApplySteamVrConfig(const SteamVrConfig& steamvr_config);

    /// 设备当前是否处于已激活状态（被 SteamVR Deactivate 后为 false）。
    /// provider 用它判断要不要重新 TrackedDeviceAdded。
    bool is_active() const { return active_.load(std::memory_order_relaxed); }

private:
    enum InputHandleId
    {
        kInput_SystemClick = 0,
        kInput_SystemTouch,
        kInput_AClick,
        kInput_ATouch,
        kInput_BClick,
        kInput_BTouch,
        kInput_TriggerValue,
        kInput_TriggerClick,
        kInput_TriggerTouch,
        kInput_GripValue,
        kInput_GripForce,
        kInput_GripClick,
        kInput_GripTouch,
        kInput_JoystickX,
        kInput_JoystickY,
        kInput_JoystickClick,
        kInput_JoystickTouch,
        // 指虎型应用（VRChat、SteamVR 面板）绑的是 /input/thumbstick，Oculus Touch 型才是
        // /input/joystick。设备对外声明为 knuckles 时两套路径都要提供，否则应用只能碰到残缺的轴。
        kInput_ThumbstickX,
        kInput_ThumbstickY,
        kInput_ThumbstickClick,
        kInput_ThumbstickTouch,
        kInput_IndexCurl,
        kInput_MiddleCurl,
        kInput_RingCurl,
        kInput_PinkyCurl,
        kInput_PoseRaw,
        kInput_PoseBase,
        kInput_PoseHandGrip,
        kInput_PoseGrip,
        kInput_PoseTip,
        kInput_PoseOpenXrAim,
        kInput_PoseOpenXrGrip,
        kInput_Haptic,
        kInput_Skeleton,
        kInput_Count
    };

    vr::EVRInputError CreateInputs(vr::PropertyContainerHandle_t container);
    bool TryBuildPoseFromTrackedSource(vr::DriverPose_t* out_pose, const ControllerPoseOffset& pose_offset);
    void FillFallbackPose(vr::DriverPose_t* out_pose, const ControllerPoseOffset& pose_offset);
    bool IsEligiblePoseSource(
        vr::TrackedDeviceIndex_t device_index,
        const std::array<vr::TrackedDevicePose_t, vr::k_unMaxTrackedDeviceCount>& poses,
        std::string* out_serial = nullptr,
        std::string* out_controller_type = nullptr,
        std::string* out_manufacturer = nullptr) const;
    vr::TrackedDeviceIndex_t ResolvePoseSourceIndex(
        const std::array<vr::TrackedDevicePose_t, vr::k_unMaxTrackedDeviceCount>& poses);
    void UpdateLoop();
    void SubmitCurrentState();
    bool RefreshControllerForwardingSetting();
    void UpdateControllerComponents(
        const ForwardedControllerState& forwarded_state,
        bool forwarding_enabled,
        std::chrono::steady_clock::time_point now);
    void SubmitBooleanComponent(InputHandleId handle, bool value);
    void SubmitScalarComponent(InputHandleId handle, float value);
    void SubmitPoseComponent(InputHandleId handle);
    void LogInputError(const char* label, vr::EVRInputError error);
    void ResetSubmittedInputCache();
    void UpdateControllerRolePriority(bool gloves_streaming);
    bool DetermineControllerRoleClaim(bool gloves_streaming);

    // 一次性把关键骨骼的位姿打进驱动日志（用于对照左右手 / 手套与手柄模式）。
    void DumpSkeletonOnce(HandSide side, const vr::VRBoneTransform_t* bones);

    std::array<vr::VRInputComponentHandle_t, kInput_Count> input_handles_ {};

    // 只在数值真正变化时才调用 SteamVR 输入接口。每帧无条件提交 20 多个组件会把
    // vrserver 的输入系统刷爆，而这些值大多数帧根本没变。
    std::array<float, kInput_Count> last_scalar_values_ {};
    std::array<bool, kInput_Count> last_scalar_submitted_ {};
    std::array<bool, kInput_Count> last_boolean_values_ {};
    std::array<bool, kInput_Count> last_boolean_submitted_ {};
    bool skeleton_submitted_ = false;
    bool skeleton_dump_pending_ = true;
    std::array<float, kFingerCount> last_skeleton_bends_ {};
    std::atomic<bool> active_ = false;
    std::thread update_thread_;

    HandSide side_ = HandSide::Right;
    AppConfig config_;
    RuntimeFrameReceiver* runtime_receiver_ = nullptr;
    ControllerBridgeReceiver* controller_receiver_ = nullptr;

    vr::TrackedDeviceIndex_t device_index_ = vr::k_unTrackedDeviceIndexInvalid;
    std::string serial_number_;
    std::string model_number_;
    vr::PropertyContainerHandle_t property_container_ = vr::k_ulInvalidPropertyContainer;
    bool controller_role_state_known_ = false;
    bool controller_role_claimed_ = false;
    std::atomic<std::uint32_t> pose_source_index_ { vr::k_unTrackedDeviceIndexInvalid };
    std::atomic<bool> using_fallback_pose_ { false };
    std::chrono::steady_clock::time_point last_pose_source_scan_ {};
    // 最近一次真的收到手套数据的时间（GetTickCount64 毫秒）。用于给"让位"加迟滞。
    std::atomic<std::uint64_t> last_gloves_streaming_ms_ { 0 };
    std::chrono::steady_clock::time_point last_settings_poll_ {};
    bool controller_forwarding_enabled_ = true;
    vr::EVRSettingsError last_settings_error_ = vr::VRSettingsError_None;
    std::atomic<std::uint64_t> last_runtime_present_ms_ { 0 };
    std::uint64_t last_logged_runtime_seq_ = 0;
    bool last_logged_runtime_present_ = false;
    std::array<float, kFingerCount> last_logged_runtime_bends_ {};
    bool last_thumb_to_index_fallback_ = false;
};

} // namespace openfinger
