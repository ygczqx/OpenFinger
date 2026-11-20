#include "driver/OpenFingerHandDevice.h"

#include "driver/DriverLog.h"
#include "driver/VrMath.h"

#include <algorithm>
#include <array>
#include <chrono>
#include <cmath>
#include <filesystem>
#include <thread>
#include <windows.h>
#include <shellapi.h>
#include <winsock2.h>
#include <ws2tcpip.h>
#include <cstdio>
#include <fstream>
#include <iterator>

namespace openfinger
{

namespace
{

constexpr const char* kInputProfilePath = "{openfinger}/input/openfinger_profile.json";
constexpr const char* kSettingsSection = "driver_openfinger";
constexpr const char* kSettingsForwardControllerInputs = "forward_controller_inputs";
constexpr const char* kSettingsOpenFingerTestWindow = "open_finger_test_window";
constexpr int kOpenFingerHandSelectionPriority = 10000;

// 没有手套数据流时用的优先级。真实控制器不设置这个属性（等于 0），
// 所以用一个负值确保左右手角色让给它们，虚拟手不再顶掉真手柄。
constexpr int kOpenFingerIdleHandSelectionPriority = -100;

// "没有手套数据就让位给真实手柄"必须带迟滞：数据流只要断几十毫秒就切换的话，
// SteamVR/VRChat 眼里的右手设备会来回换人，逐指追踪会因此失效（应用会改用真实手柄
// 的握把去合拢整只手）。只有连续这么久收不到数据才真正让位。
constexpr std::uint64_t kControllerRoleReleaseDelayMs = 3000;
// 配置文件热加载的检查间隔。切换"手柄/手套"模式时驱动靠它感知变化，无需重启 SteamVR。
// 取 500ms：stat 一次配置文件的代价可以忽略，这样从点按钮到驱动改完角色优先级不超过半秒。
constexpr std::uint64_t kSteamVrConfigCheckIntervalMs = 500;
constexpr auto kSettingsPollInterval = std::chrono::milliseconds(500);
constexpr auto kForwardedControllerFreshFor = std::chrono::milliseconds(250);
constexpr std::uint64_t kRuntimePresenceHoldMs = 600;   // 允许 GUI 偶发卡顿，避免角色反复释放
constexpr ULONGLONG kFingerTestLaunchCooldownMs = 2000;

// 标量组件的重复提交阈值。手指弯曲 / 摇杆的可见精度远高于 1e-4。
constexpr float kScalarChangeEpsilon = 1.0e-4f;

// 位姿源属性校验（每个候选设备 4~6 次属性读取，最坏 64 个索引）代价很高，
// 只在缓存失效时限速重扫，避免每帧全量扫描。
constexpr auto kPoseSourceScanInterval = std::chrono::milliseconds(250);

std::atomic<ULONGLONG> g_last_finger_test_launch_ms { 0 };

vr::HmdMatrix34_t IdentityPoseOffset()
{
    vr::HmdMatrix34_t identity {};
    identity.m[0][0] = 1.0f;
    identity.m[1][1] = 1.0f;
    identity.m[2][2] = 1.0f;
    return identity;
}

const char* SkeletonInputPath(HandSide side)
{
    return side == HandSide::Left ? "/input/skeleton/left" : "/input/skeleton/right";
}

const char* SkeletonBodyPath(HandSide side)
{
    return side == HandSide::Left ? "/skeleton/hand/left" : "/skeleton/hand/right";
}

const char* PrimaryButtonPath(HandSide side)
{
    return side == HandSide::Left ? "/input/x" : "/input/a";
}

const char* SecondaryButtonPath(HandSide side)
{
    return side == HandSide::Left ? "/input/y" : "/input/b";
}

const char* RenderModelName(HandSide side)
{
    (void)side;
    return "";
}

const SteamVrConfig::ControllerStyleConfig& ControllerStyleFor(const AppConfig& config, HandSide side)
{
    return side == HandSide::Left ? config.steamvr.left_style : config.steamvr.right_style;
}

struct ResolvedControllerStyle
{
    std::string display_name;
    std::string controller_type;
    std::string render_model;
    std::string input_profile_path = kInputProfilePath;
};

ResolvedControllerStyle ResolveControllerStyle(const AppConfig& config, HandSide side)
{
    const auto& style = ControllerStyleFor(config, side);
    const std::string style_id = style.style_id.empty() ? "knuckles" : style.style_id;
    ResolvedControllerStyle resolved;
    resolved.display_name = side == HandSide::Left ? "OpenFinger Left Hand" : "OpenFinger Right Hand";

    if (style_id == "oculus_touch"
        || style_id == "quest_1"
        || style_id == "quest_2"
        || style_id == "quest_3"
        || style_id == "quest_3s"
        || style_id == "quest_pro"
        || style_id == "rift_s")
    {
        resolved.controller_type = "oculus_touch";
        resolved.display_name = side == HandSide::Left ? "OpenFinger Quest Left" : "OpenFinger Quest Right";
    }
    else if (style_id == "vive_controller")
    {
        resolved.controller_type = "vive_controller";
        resolved.display_name = side == HandSide::Left ? "OpenFinger Vive Left" : "OpenFinger Vive Right";
    }
    else if (style_id == "vive_tracker"
        || style_id == "vive_tracker_2018"
        || style_id == "vive_tracker_3"
        || style_id == "vive_tracker_ultimate")
    {
        resolved.controller_type = "vive_tracker";
        resolved.display_name = side == HandSide::Left ? "OpenFinger Tracker Left" : "OpenFinger Tracker Right";
    }
    else if (style_id == "pico_controller"
        || style_id == "pico_neo3"
        || style_id == "pico_neo3_link"
        || style_id == "pico_4"
        || style_id == "pico_4_ultra")
    {
        resolved.controller_type = "pico_controller";
        resolved.display_name = side == HandSide::Left ? "OpenFinger Pico Left" : "OpenFinger Pico Right";
    }
    else
    {
        resolved.controller_type = "knuckles";
    }

    if (!style.controller_type_override.empty())
    {
        resolved.controller_type = style.controller_type_override;
    }

    if (!style.render_model_override.empty())
    {
        resolved.render_model = style.render_model_override;
    }

    if (!style.display_name.empty())
    {
        resolved.display_name = style.display_name;
    }

    return resolved;
}

vr::ETrackedControllerRole ControllerRole(HandSide side)
{
    return side == HandSide::Left ? vr::TrackedControllerRole_LeftHand : vr::TrackedControllerRole_RightHand;
}

bool ShouldMirrorThumbToIndex(const std::array<float, kFingerCount>& bends)
{
    if (!std::isfinite(bends[0]) || bends[0] < 0.05f)
    {
        return false;
    }

    for (std::size_t index = 1; index < bends.size(); ++index)
    {
        if (std::isfinite(bends[index]) && bends[index] >= 0.05f)
        {
            return false;
        }
    }

    return true;
}

std::filesystem::path GetCurrentModulePath()
{
    HMODULE module_handle = nullptr;
    if (!GetModuleHandleExW(
            GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
            reinterpret_cast<LPCWSTR>(&GetCurrentModulePath),
            &module_handle))
    {
        return {};
    }

    wchar_t buffer[MAX_PATH];
    const DWORD length = GetModuleFileNameW(module_handle, buffer, MAX_PATH);
    if (length == 0 || length >= MAX_PATH)
    {
        return {};
    }

    return std::filesystem::path(std::wstring(buffer, length));
}

std::filesystem::path FindFingerTestExecutable()
{
    const auto module_path = GetCurrentModulePath();
    if (module_path.empty())
    {
        return {};
    }

    auto current = module_path.parent_path();
    for (int i = 0; i < 8 && !current.empty(); ++i)
    {
        const std::array<std::filesystem::path, 2> candidates =
        {
            current / "src" / "OpenFinger.Control" / "bin",
            current / "OpenFinger.Control"
        };

        for (const auto& bin_root : candidates)
        {
            if (!std::filesystem::exists(bin_root))
            {
                continue;
            }

            for (const auto& entry : std::filesystem::recursive_directory_iterator(bin_root))
            {
                if (!entry.is_regular_file())
                {
                    continue;
                }

                if (entry.path().filename() == L"OpenFinger.Control.exe")
                {
                    return entry.path();
                }
            }
        }

        if (current == current.root_path())
        {
            break;
        }
        current = current.parent_path();
    }

    return {};
}

bool AcquireFingerTestLaunchSlot()
{
    const ULONGLONG now = GetTickCount64();
    ULONGLONG previous = g_last_finger_test_launch_ms.load(std::memory_order_relaxed);
    while (true)
    {
        if (previous != 0 && (now - previous) < kFingerTestLaunchCooldownMs)
        {
            return false;
        }

        if (g_last_finger_test_launch_ms.compare_exchange_weak(previous, now, std::memory_order_relaxed))
        {
            return true;
        }
    }
}

void MaybeLaunchFingerTestWindow()
{
    vr::EVRSettingsError read_error = vr::VRSettingsError_None;
    const bool requested = vr::VRSettings()->GetBool(kSettingsSection, kSettingsOpenFingerTestWindow, &read_error);
    if (read_error != vr::VRSettingsError_None && read_error != vr::VRSettingsError_UnsetSettingHasNoDefault)
    {
        DriverLog(
            "OpenFinger settings read failed for %s/%s: %s",
            kSettingsSection,
            kSettingsOpenFingerTestWindow,
            vr::VRSettings()->GetSettingsErrorNameFromEnum(read_error));
        return;
    }

    if (!requested)
    {
        return;
    }

    vr::EVRSettingsError write_error = vr::VRSettingsError_None;
    vr::VRSettings()->SetBool(kSettingsSection, kSettingsOpenFingerTestWindow, false, &write_error);
    if (write_error != vr::VRSettingsError_None)
    {
        DriverLog(
            "OpenFinger settings write failed for %s/%s: %s",
            kSettingsSection,
            kSettingsOpenFingerTestWindow,
            vr::VRSettings()->GetSettingsErrorNameFromEnum(write_error));
    }

    if (!AcquireFingerTestLaunchSlot())
    {
        return;
    }

    const auto executable = FindFingerTestExecutable();
    if (executable.empty())
    {
        DriverLog("OpenFinger could not locate OpenFinger.Control.exe for finger test window");
        return;
    }

    const auto result = reinterpret_cast<INT_PTR>(
        ShellExecuteW(nullptr, L"open", executable.c_str(), L"--finger-test", executable.parent_path().c_str(), SW_SHOWNORMAL));
    if (result <= 32)
    {
        DriverLog("OpenFinger finger test window launch failed with ShellExecute code %Id", result);
        return;
    }

    DriverLog("OpenFinger launched finger test window: %ls", executable.c_str());
}


void ApplyPoseOffsetToDriverPose(vr::DriverPose_t* pose, const ControllerPoseOffset& offset)
{
    if (pose == nullptr)
    {
        return;
    }

    const vr::HmdQuaternion_t base_rotation = pose->qRotation;
    const vr::HmdQuaternion_t offset_rotation = HmdQuaternionFromEulerAngles(
        DegToRad(offset.rotation_roll),
        DegToRad(offset.rotation_pitch),
        DegToRad(offset.rotation_yaw));
    const vr::HmdVector3_t local_position_offset = { offset.position_x, offset.position_y, offset.position_z };
    const vr::HmdVector3_t world_position_offset = local_position_offset * base_rotation;

    pose->vecPosition[0] += world_position_offset.v[0];
    pose->vecPosition[1] += world_position_offset.v[1];
    pose->vecPosition[2] += world_position_offset.v[2];
    pose->qRotation = base_rotation * offset_rotation;
}

} // namespace

OpenFingerHandDevice::OpenFingerHandDevice(
    HandSide side,
    const AppConfig& config,
    RuntimeFrameReceiver* runtime_receiver,
    ControllerBridgeReceiver* controller_receiver)
    : side_(side),
      config_(config),
      runtime_receiver_(runtime_receiver),
      controller_receiver_(controller_receiver)
{
    serial_number_ = side_ == HandSide::Left ? "OpenFinger-Left-001" : "OpenFinger-Right-001";
    model_number_ = ResolveControllerStyle(config_, side_).display_name;
}

OpenFingerHandDevice::~OpenFingerHandDevice()
{
    Deactivate();
}

vr::EVRInitError OpenFingerHandDevice::Activate(uint32_t object_id)
{
    device_index_ = object_id;

    const vr::PropertyContainerHandle_t container = vr::VRProperties()->TrackedDeviceToPropertyContainer(device_index_);
    const auto style = ResolveControllerStyle(config_, side_);
    vr::VRProperties()->SetStringProperty(container, vr::Prop_ModelNumber_String, model_number_.c_str());
    vr::VRProperties()->SetStringProperty(container, vr::Prop_ManufacturerName_String, "OpenFinger");
    vr::VRProperties()->SetStringProperty(container, vr::Prop_SerialNumber_String, serial_number_.c_str());
    vr::VRProperties()->SetStringProperty(container, vr::Prop_InputProfilePath_String, style.input_profile_path.c_str());
    vr::VRProperties()->SetStringProperty(container, vr::Prop_ControllerType_String, style.controller_type.c_str());
    // Prop_ControllerType_String 不只是"外观"：SteamVR 和 VRChat 都按它匹配默认绑定。
    // VRChat 自带的 bindings_knuckles.json / bindings_oculus_touch.json / bindings_vive_controller.json
    // 里才有 /user/hand/*/input/skeleton/* 到 SkeletonLeftHand/SkeletonRightHand 的绑定，
    // pico_controller / vive_tracker 这些类型没有骨架绑定。
    // 报告成没有骨架绑定的类型时：SteamVR Home 仍直接渲染骨架（看起来手指能弯），
    // 但 VRChat 的骨架动作没有绑定，avatar 手指不会跟着弯。
    if (style.controller_type != "knuckles")
    {
        DriverLog(
            "OpenFinger %s controller type is '%s': VRChat binds /input/skeleton/* only for controller types it "
            "ships bindings for (knuckles/oculus_touch/vive_controller). If avatar fingers do not bend in VRChat, "
            "switch the controller preset to 'Valve Index / Knuckles'.",
            side_ == HandSide::Left ? "left" : "right",
            style.controller_type.c_str());
    }
    vr::VRProperties()->SetStringProperty(container, vr::Prop_RenderModelName_String, style.render_model.empty() ? RenderModelName(side_) : style.render_model.c_str());
    vr::VRProperties()->SetStringProperty(
        container,
        vr::Prop_RegisteredDeviceType_String,
        side_ == HandSide::Left ? "openfinger/left_hand" : "openfinger/right_hand");
    property_container_ = container;
    // 先按"没有手套数据"处理：SubmitCurrentState 拿到真实手套数据后会改成抢占角色。
    // claim_hand_role 关闭时永远不抢，角色留给真实控制器（真实手柄按键/摇杆可原生使用）。
    controller_role_claimed_ = config_.steamvr.claim_hand_role
        && !config_.steamvr.yield_controller_role_without_gloves;
    controller_role_state_known_ = true;
    // 角色提示保持固定为对应的手（不要用 OptOut，否则之后无法重新获得角色）。
    vr::VRProperties()->SetInt32Property(
        container,
        vr::Prop_ControllerRoleHint_Int32,
        static_cast<int32_t>(ControllerRole(side_)));
    vr::VRProperties()->SetInt32Property(
        container,
        vr::Prop_ControllerHandSelectionPriority_Int32,
        controller_role_claimed_ ? kOpenFingerHandSelectionPriority : kOpenFingerIdleHandSelectionPriority);
    vr::VRProperties()->SetBoolProperty(container, vr::Prop_DeviceCanPowerOff_Bool, false);
    vr::VRProperties()->SetBoolProperty(container, vr::Prop_DeviceIsWireless_Bool, true);

    const vr::EVRInputError input_error = CreateInputs(container);
    if (input_error != vr::VRInputError_None)
    {
        LogInputError("CreateInputs", input_error);
        return vr::VRInitError_Driver_Failed;
    }

    active_ = true;
    // 重新激活时 SteamVR 侧的组件状态是新的，必须让变化检测缓存失效，
    // 否则值没变就会被误判成"已经提交过"而永远不上报。
    ResetSubmittedInputCache();
    pose_source_index_.store(vr::k_unTrackedDeviceIndexInvalid);
    last_pose_source_scan_ = {};
    last_gloves_streaming_ms_.store(0);
    RefreshControllerForwardingSetting();
    SubmitCurrentState();
    update_thread_ = std::thread(&OpenFingerHandDevice::UpdateLoop, this);

    DriverLog("OpenFinger %s activated", side_ == HandSide::Left ? "left hand" : "right hand");
    return vr::VRInitError_None;
}

void OpenFingerHandDevice::Deactivate()
{
    if (active_.exchange(false))
    {
        if (update_thread_.joinable())
        {
            update_thread_.join();
        }
    }

    device_index_ = vr::k_unTrackedDeviceIndexInvalid;
    property_container_ = vr::k_ulInvalidPropertyContainer;
    controller_role_state_known_ = false;
    controller_role_claimed_ = false;
}

void OpenFingerHandDevice::EnterStandby()
{
}

void* OpenFingerHandDevice::GetComponent(const char* component_name_and_version)
{
    (void)component_name_and_version;
    return nullptr;
}

void OpenFingerHandDevice::DebugRequest(const char* request, char* response_buffer, uint32_t response_buffer_size)
{
    (void)request;
    if (response_buffer_size >= 1)
    {
        response_buffer[0] = '\0';
    }
}


namespace
{
    // 把驱动真正应用到骨架上的弯曲值发回 GUI（预览页的 VRC 模式用它）。
    // 只是调试可视化用的单向回传，出错就静默放弃，绝不影响驱动本体。
    void PublishCurlsToPreview(const std::array<float, kFingerCount>& bends)
    {
        static SOCKET socket_handle = INVALID_SOCKET;
        static sockaddr_in target {};
        static bool init_failed = false;

        if (init_failed)
        {
            return;
        }

        if (socket_handle == INVALID_SOCKET)
        {
            socket_handle = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP);
            if (socket_handle == INVALID_SOCKET)
            {
                init_failed = true;
                return;
            }

            target.sin_family = AF_INET;
            target.sin_port = htons(39005);
            target.sin_addr.s_addr = inet_addr("127.0.0.1");
        }

        char buffer[128];
        const int length = std::snprintf(
            buffer,
            sizeof(buffer),
            "OFSKEL,%llu,%.4f,%.4f,%.4f,%.4f,%.4f",
            static_cast<unsigned long long>(GetTickCount64()),
            bends[0], bends[1], bends[2], bends[3], bends[4]);

        if (length > 0)
        {
            sendto(
                socket_handle,
                buffer,
                static_cast<int>(length),
                0,
                reinterpret_cast<const sockaddr*>(&target),
                sizeof(target));
        }
    }
}

vr::DriverPose_t OpenFingerHandDevice::GetPose()
{
    vr::DriverPose_t pose {};
    ControllerPoseOffset pose_offset;

    // 手柄模式（claim_hand_role=false）：主动上报"未连接"，让 SteamVR 断开这台设备，
    // 状态窗口里不再显示"已启用"。这是 0.3.5 / 0.4.0 的行为，也是唯一能让设备真正
    // 从"已启用"里消失的方式（poseIsValid=false 只会显示待机，仍占着一个设备位）。
    //
    // 代价：SteamVR 会 Deactivate 本设备 → UpdateLoop 停止。所以配置热加载**不能**放在
    // 设备的 UpdateLoop 里，已移到 OpenFingerServerProvider::RunFrame()（SteamVR 每帧调用，
    // 不受设备 Deactivate 影响），切回手套时仍然能立即恢复。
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
    const auto runtime_frame_fresh_for = std::chrono::milliseconds(kRuntimePresenceHoldMs);

    if (runtime_receiver_ == nullptr)
    {
        // 没有运行时接收器（端口被占用/初始化失败）：无法判断手套是否在线。
        // 这时不能回退到"合成姿态 + 已连接"，否则手套关掉后虚拟控制器会一直挂在 SteamVR 里。
        static bool logged_missing_receiver = false;
        if (!logged_missing_receiver)
        {
            logged_missing_receiver = true;
            DriverLog(
                "OpenFinger %s has no runtime receiver; reporting disconnected",
                ToString(side_).data());
        }

        pose.result = vr::TrackingResult_Uninitialized;
        pose.poseIsValid = false;
        pose.deviceIsConnected = false;
        pose.qWorldFromDriverRotation = { 1.0, 0.0, 0.0, 0.0 };
        pose.qDriverFromHeadRotation = { 1.0, 0.0, 0.0, 0.0 };
        pose.qRotation = { 1.0, 0.0, 0.0, 0.0 };
        return pose;
    }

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
            const HandRuntimeState& hand_state = side_ == HandSide::Left ? frame.left : frame.right;
            pose_offset = hand_state.pose_offset;
            if (!hand_state.present)
            {
                const std::uint64_t now = GetTickCount64();
                const std::uint64_t last_present = last_runtime_present_ms_.load(std::memory_order_relaxed);
                if (last_present == 0 || (now - last_present) >= kRuntimePresenceHoldMs)
                {
                    pose.poseTimeOffset = 0.0;
                    pose.qWorldFromDriverRotation = { 1.0, 0.0, 0.0, 0.0 };
                    pose.qDriverFromHeadRotation = { 1.0, 0.0, 0.0, 0.0 };
                    pose.qRotation = { 1.0, 0.0, 0.0, 0.0 };
                    pose.result = vr::TrackingResult_Uninitialized;
                    pose.poseIsValid = false;
                    pose.deviceIsConnected = false;
                    pose.willDriftInYaw = false;
                    pose.shouldApplyHeadModel = false;
                    return pose;
                }
            }
        }
    }

    if (!TryBuildPoseFromTrackedSource(&pose, pose_offset))
    {
        FillFallbackPose(&pose, pose_offset);
    }

    return pose;
}

const std::string& OpenFingerHandDevice::serial_number() const
{
    return serial_number_;
}

HandSide OpenFingerHandDevice::side() const
{
    return side_;
}

vr::EVRInputError OpenFingerHandDevice::CreateInputs(vr::PropertyContainerHandle_t container)
{
    vr::EVRInputError error = vr::VRDriverInput()->CreateBooleanComponent(
        container, "/input/system/click", &input_handles_[kInput_SystemClick]);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateBooleanComponent(
        container, "/input/system/touch", &input_handles_[kInput_SystemTouch]);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateBooleanComponent(
        container, side_ == HandSide::Left ? "/input/x/click" : "/input/a/click", &input_handles_[kInput_AClick]);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateBooleanComponent(
        container, side_ == HandSide::Left ? "/input/x/touch" : "/input/a/touch", &input_handles_[kInput_ATouch]);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateBooleanComponent(
        container, side_ == HandSide::Left ? "/input/y/click" : "/input/b/click", &input_handles_[kInput_BClick]);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateBooleanComponent(
        container, side_ == HandSide::Left ? "/input/y/touch" : "/input/b/touch", &input_handles_[kInput_BTouch]);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateScalarComponent(
        container, "/input/trigger/value", &input_handles_[kInput_TriggerValue], vr::VRScalarType_Absolute, vr::VRScalarUnits_NormalizedOneSided);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateBooleanComponent(
        container, "/input/trigger/click", &input_handles_[kInput_TriggerClick]);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateBooleanComponent(
        container, "/input/trigger/touch", &input_handles_[kInput_TriggerTouch]);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateScalarComponent(
        container, "/input/grip/value", &input_handles_[kInput_GripValue], vr::VRScalarType_Absolute, vr::VRScalarUnits_NormalizedOneSided);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateScalarComponent(
        container, "/input/grip/force", &input_handles_[kInput_GripForce], vr::VRScalarType_Absolute, vr::VRScalarUnits_NormalizedOneSided);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateBooleanComponent(
        container, "/input/grip/click", &input_handles_[kInput_GripClick]);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateBooleanComponent(
        container, "/input/grip/touch", &input_handles_[kInput_GripTouch]);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateScalarComponent(
        container, "/input/joystick/x", &input_handles_[kInput_JoystickX], vr::VRScalarType_Absolute, vr::VRScalarUnits_NormalizedTwoSided);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateScalarComponent(
        container, "/input/joystick/y", &input_handles_[kInput_JoystickY], vr::VRScalarType_Absolute, vr::VRScalarUnits_NormalizedTwoSided);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateBooleanComponent(
        container, "/input/joystick/click", &input_handles_[kInput_JoystickClick]);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateBooleanComponent(
        container, "/input/joystick/touch", &input_handles_[kInput_JoystickTouch]);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    // 同一根摇杆再以 thumbstick 命名暴露一套（指虎型应用按这个路径绑定）。
    error = vr::VRDriverInput()->CreateScalarComponent(
        container, "/input/thumbstick/x", &input_handles_[kInput_ThumbstickX], vr::VRScalarType_Absolute, vr::VRScalarUnits_NormalizedTwoSided);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateScalarComponent(
        container, "/input/thumbstick/y", &input_handles_[kInput_ThumbstickY], vr::VRScalarType_Absolute, vr::VRScalarUnits_NormalizedTwoSided);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateBooleanComponent(
        container, "/input/thumbstick/click", &input_handles_[kInput_ThumbstickClick]);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateBooleanComponent(
        container, "/input/thumbstick/touch", &input_handles_[kInput_ThumbstickTouch]);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateScalarComponent(
        container, "/input/finger/index", &input_handles_[kInput_IndexCurl], vr::VRScalarType_Absolute, vr::VRScalarUnits_NormalizedOneSided);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateScalarComponent(
        container, "/input/finger/middle", &input_handles_[kInput_MiddleCurl], vr::VRScalarType_Absolute, vr::VRScalarUnits_NormalizedOneSided);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateScalarComponent(
        container, "/input/finger/ring", &input_handles_[kInput_RingCurl], vr::VRScalarType_Absolute, vr::VRScalarUnits_NormalizedOneSided);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateScalarComponent(
        container, "/input/finger/pinky", &input_handles_[kInput_PinkyCurl], vr::VRScalarType_Absolute, vr::VRScalarUnits_NormalizedOneSided);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreatePoseComponent(container, "/pose/raw", &input_handles_[kInput_PoseRaw]);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreatePoseComponent(container, "/pose/base", &input_handles_[kInput_PoseBase]);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreatePoseComponent(container, "/pose/handgrip", &input_handles_[kInput_PoseHandGrip]);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreatePoseComponent(container, "/pose/grip", &input_handles_[kInput_PoseGrip]);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreatePoseComponent(container, "/pose/tip", &input_handles_[kInput_PoseTip]);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreatePoseComponent(container, "/pose/openxr_aim", &input_handles_[kInput_PoseOpenXrAim]);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreatePoseComponent(container, "/pose/openxr_grip", &input_handles_[kInput_PoseOpenXrGrip]);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateHapticComponent(container, "/output/haptic", &input_handles_[kInput_Haptic]);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    error = vr::VRDriverInput()->CreateSkeletonComponent(
        container,
        SkeletonInputPath(side_),
        SkeletonBodyPath(side_),
        "/pose/raw",
        // 必须是 Partial，不要"顺手改成 Full"。
        // 依据 VRChat 官方《SteamVR Skeletal Hand Tracking Driver Guide》：
        //   - Partial 的定义就包含"只测量手指弯曲的手套"（Index / Etee / glove），正是本项目的形态；
        //   - 当且仅当等级为 Full 时，VRChat 才会把骨架当作"玩法输入"（拇指捏合手势、
        //     菜单点击、移动等），于是手指表现为离散手势而不是随弯曲值连续变化；
        //   - 而 avatar 手部的动画只取 SkeletonLeftHand/SkeletonRightHand 的
        //     VRSkeletalMotionRange_WithoutController 数据，与本等级无关。
        vr::VRSkeletalTracking_Partial,
        nullptr,
        0,
        &input_handles_[kInput_Skeleton]);
    if (error != vr::VRInputError_None)
    {
        return error;
    }

    SubmitPoseComponent(kInput_PoseRaw);
    SubmitPoseComponent(kInput_PoseBase);
    SubmitPoseComponent(kInput_PoseHandGrip);
    SubmitPoseComponent(kInput_PoseGrip);
    SubmitPoseComponent(kInput_PoseTip);
    SubmitPoseComponent(kInput_PoseOpenXrAim);
    SubmitPoseComponent(kInput_PoseOpenXrGrip);
    return vr::VRInputError_None;
}

bool OpenFingerHandDevice::TryBuildPoseFromTrackedSource(vr::DriverPose_t* out_pose, const ControllerPoseOffset& pose_offset)
{
    if (out_pose == nullptr)
    {
        return false;
    }

    std::array<vr::TrackedDevicePose_t, vr::k_unMaxTrackedDeviceCount> poses {};
    vr::VRServerDriverHost()->GetRawTrackedDevicePoses(0.0f, poses.data(), static_cast<uint32_t>(poses.size()));

    const vr::TrackedDeviceIndex_t source_index = ResolvePoseSourceIndex(poses);
    if (source_index == vr::k_unTrackedDeviceIndexInvalid)
    {
        return false;
    }

    const vr::TrackedDevicePose_t& source_pose = poses[source_index];
    if (!source_pose.bDeviceIsConnected || !source_pose.bPoseIsValid)
    {
        return false;
    }

    out_pose->poseTimeOffset = 0.0;
    out_pose->qWorldFromDriverRotation = { 1.0, 0.0, 0.0, 0.0 };
    out_pose->qDriverFromHeadRotation = { 1.0, 0.0, 0.0, 0.0 };

    const vr::HmdVector3_t position = HmdVector3From34Matrix(source_pose.mDeviceToAbsoluteTracking);
    const vr::HmdQuaternion_t orientation = HmdQuaternionFromMatrix(source_pose.mDeviceToAbsoluteTracking);

    out_pose->vecPosition[0] = position.v[0];
    out_pose->vecPosition[1] = position.v[1];
    out_pose->vecPosition[2] = position.v[2];

    out_pose->vecVelocity[0] = source_pose.vVelocity.v[0];
    out_pose->vecVelocity[1] = source_pose.vVelocity.v[1];
    out_pose->vecVelocity[2] = source_pose.vVelocity.v[2];

    out_pose->vecAngularVelocity[0] = source_pose.vAngularVelocity.v[0];
    out_pose->vecAngularVelocity[1] = source_pose.vAngularVelocity.v[1];
    out_pose->vecAngularVelocity[2] = source_pose.vAngularVelocity.v[2];

    out_pose->qRotation = orientation;
    out_pose->result = source_pose.eTrackingResult;
    out_pose->poseIsValid = true;
    out_pose->deviceIsConnected = true;
    out_pose->willDriftInYaw = false;
    out_pose->shouldApplyHeadModel = false;
    ApplyPoseOffsetToDriverPose(out_pose, pose_offset);

    if (using_fallback_pose_.exchange(false))
    {
        DriverLog("OpenFinger %s resumed tracked pose following from device index %u", ToString(side_).data(), source_index);
    }

    return true;
}

void OpenFingerHandDevice::FillFallbackPose(vr::DriverPose_t* out_pose, const ControllerPoseOffset& pose_offset)
{
    if (out_pose == nullptr)
    {
        return;
    }

    out_pose->qWorldFromDriverRotation = { 1.0, 0.0, 0.0, 0.0 };
    out_pose->qDriverFromHeadRotation = { 1.0, 0.0, 0.0, 0.0 };
    out_pose->qRotation = { 1.0, 0.0, 0.0, 0.0 };

    vr::TrackedDevicePose_t hmd_pose {};
    vr::VRServerDriverHost()->GetRawTrackedDevicePoses(0.0f, &hmd_pose, 1);

    const double hand_sign = side_ == HandSide::Left ? -1.0 : 1.0;
    if (hmd_pose.bPoseIsValid)
    {
        const vr::HmdVector3_t hmd_position = HmdVector3From34Matrix(hmd_pose.mDeviceToAbsoluteTracking);
        const vr::HmdQuaternion_t hmd_orientation = HmdQuaternionFromMatrix(hmd_pose.mDeviceToAbsoluteTracking);
        const vr::HmdQuaternion_t offset_orientation = HmdQuaternionFromEulerAngles(DegToRad(90.0), DegToRad(90.0 * hand_sign), 0.0);
        out_pose->qRotation = hmd_orientation * offset_orientation;

        const vr::HmdVector3_t offset_position = { static_cast<float>(0.18f * hand_sign), 0.08f, -0.45f };
        const vr::HmdVector3_t world_position = hmd_position + (offset_position * hmd_orientation);

        out_pose->vecPosition[0] = world_position.v[0];
        out_pose->vecPosition[1] = world_position.v[1];
        out_pose->vecPosition[2] = world_position.v[2];
    }
    else
    {
        out_pose->vecPosition[0] = 0.18 * hand_sign;
        out_pose->vecPosition[1] = 1.2;
        out_pose->vecPosition[2] = -0.45;
    }

    out_pose->poseIsValid = true;
    out_pose->deviceIsConnected = true;
    out_pose->result = vr::TrackingResult_Running_OK;
    out_pose->willDriftInYaw = false;
    out_pose->shouldApplyHeadModel = false;
    ApplyPoseOffsetToDriverPose(out_pose, pose_offset);

    if (!using_fallback_pose_.exchange(true))
    {
        DriverLog("OpenFinger %s could not find tracked pose source; falling back to synthetic pose", ToString(side_).data());
    }
}

bool OpenFingerHandDevice::IsEligiblePoseSource(
    vr::TrackedDeviceIndex_t tracked_device_index,
    const std::array<vr::TrackedDevicePose_t, vr::k_unMaxTrackedDeviceCount>& poses,
    std::string* out_serial,
    std::string* out_controller_type,
    std::string* out_manufacturer) const
{
    if (tracked_device_index == vr::k_unTrackedDeviceIndexInvalid || tracked_device_index == device_index_)
    {
        return false;
    }

    if (tracked_device_index >= poses.size() || !poses[tracked_device_index].bDeviceIsConnected)
    {
        return false;
    }

    vr::CVRPropertyHelpers* properties = vr::VRProperties();
    const vr::PropertyContainerHandle_t container = properties->TrackedDeviceToPropertyContainer(tracked_device_index);

    vr::ETrackedPropertyError error = vr::TrackedProp_Success;
    const int device_class = properties->GetInt32Property(container, vr::Prop_DeviceClass_Int32, &error);
    if (error != vr::TrackedProp_Success || device_class != vr::TrackedDeviceClass_Controller)
    {
        return false;
    }

    error = vr::TrackedProp_Success;
    const int role_hint = properties->GetInt32Property(container, vr::Prop_ControllerRoleHint_Int32, &error);
    if (error != vr::TrackedProp_Success || role_hint != ControllerRole(side_))
    {
        return false;
    }

    error = vr::TrackedProp_Success;
    const std::string serial = properties->GetStringProperty(container, vr::Prop_SerialNumber_String, &error);
    if (error != vr::TrackedProp_Success || serial.empty() || serial == serial_number_)
    {
        return false;
    }

    if (out_serial != nullptr)
    {
        *out_serial = serial;
    }

    if (out_controller_type != nullptr)
    {
        error = vr::TrackedProp_Success;
        *out_controller_type = properties->GetStringProperty(container, vr::Prop_ControllerType_String, &error);
    }

    if (out_manufacturer != nullptr)
    {
        error = vr::TrackedProp_Success;
        *out_manufacturer = properties->GetStringProperty(container, vr::Prop_ManufacturerName_String, &error);
    }

    return true;
}

vr::TrackedDeviceIndex_t OpenFingerHandDevice::ResolvePoseSourceIndex(
    const std::array<vr::TrackedDevicePose_t, vr::k_unMaxTrackedDeviceCount>& poses)
{
    const auto cached_index = static_cast<vr::TrackedDeviceIndex_t>(pose_source_index_.load());

    // 快速路径：缓存索引仍然连接且位姿有效就直接复用。位姿数组已经在手上，
    // 这两个判断是零成本；而 IsEligiblePoseSource 每次要读 2 个 int 属性和 1 个字符串属性。
    if (cached_index != vr::k_unTrackedDeviceIndexInvalid
        && cached_index != device_index_
        && cached_index < poses.size()
        && poses[cached_index].bDeviceIsConnected
        && poses[cached_index].bPoseIsValid)
    {
        return cached_index;
    }

    // 慢速路径：属性校验与全量扫描按 kPoseSourceScanInterval 限速。
    // 限速窗口内沿用缓存值，由调用方根据连接/位姿有效性决定是否回退到合成位姿。
    const auto now = std::chrono::steady_clock::now();
    if (last_pose_source_scan_.time_since_epoch().count() != 0
        && (now - last_pose_source_scan_) < kPoseSourceScanInterval)
    {
        return cached_index;
    }

    last_pose_source_scan_ = now;

    if (IsEligiblePoseSource(cached_index, poses))
    {
        return cached_index;
    }

    vr::TrackedDeviceIndex_t resolved_index = vr::k_unTrackedDeviceIndexInvalid;
    std::string serial;
    std::string controller_type;
    std::string manufacturer;

    for (vr::TrackedDeviceIndex_t index = 0; index < poses.size(); ++index)
    {
        if (IsEligiblePoseSource(index, poses, &serial, &controller_type, &manufacturer))
        {
            resolved_index = index;
            break;
        }
    }

    const auto previous_index = static_cast<vr::TrackedDeviceIndex_t>(pose_source_index_.exchange(resolved_index));
    if (resolved_index != previous_index)
    {
        if (resolved_index == vr::k_unTrackedDeviceIndexInvalid)
        {
            DriverLog("OpenFinger %s lost tracked pose source", ToString(side_).data());
        }
        else
        {
            DriverLog(
                "OpenFinger %s pose source locked to device index %u serial '%s' manufacturer '%s' controller_type '%s'",
                ToString(side_).data(),
                resolved_index,
                serial.c_str(),
                manufacturer.c_str(),
                controller_type.c_str());
        }
    }

    return resolved_index;
}

void OpenFingerHandDevice::UpdateLoop()
{
    using clock = std::chrono::steady_clock;
    const int hz = std::max(10, config_.steamvr.update_hz);
    const auto frame_interval = std::chrono::duration_cast<clock::duration>(std::chrono::duration<double>(1.0 / static_cast<double>(hz)));

    auto next_frame = clock::now();

    while (active_)
    {
        SubmitCurrentState();

        next_frame += frame_interval;
        const auto finished = clock::now();
        if (next_frame <= finished)
        {
            // 单帧耗时超过周期时不要补跑空转。原来的 sleep_until(frame_start + interval)
            // 在这种情况下会立即返回，把更新线程变成忙等，反过来继续压迫 vrserver。
            next_frame = finished + frame_interval;
        }

        std::this_thread::sleep_until(next_frame);
    }
}

void OpenFingerHandDevice::SubmitCurrentState()
{
    if (device_index_ == vr::k_unTrackedDeviceIndexInvalid)
    {
        return;
    }

    // 配置热加载不在这里做：由 OpenFingerServerProvider::RunFrame() 统一读取并调用
    // ApplySteamVrConfig()。因为手柄模式下本设备会被 Deactivate，UpdateLoop 停止，
    // 放在这里会导致切回手套时读不到新配置。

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

    RuntimeFrame frame;
    const auto runtime_frame_fresh_for = std::chrono::milliseconds(kRuntimePresenceHoldMs);
    const bool has_frame = runtime_receiver_ != nullptr && runtime_receiver_->CopyLatestFrame(&frame);
    const bool frame_fresh = has_frame && runtime_receiver_ != nullptr && runtime_receiver_->IsLatestFrameFresh(runtime_frame_fresh_for);
    const bool use_frame = has_frame && frame_fresh;
    RuntimeFrame empty_frame;
    empty_frame.left.side = HandSide::Left;
    empty_frame.right.side = HandSide::Right;
    const HandRuntimeState& hand_state = !use_frame
        ? (side_ == HandSide::Left ? empty_frame.left : empty_frame.right)
        : (side_ == HandSide::Left ? frame.left : frame.right);

    // 只有真的在收到手套数据流时才抢占左手/右手角色。没有数据时让位给真实控制器，
    // 否则装了 OpenFinger 之后真手柄会被顶掉、在 SteamVR 里无法使用。
    UpdateControllerRolePriority(use_frame && hand_state.present && !hand_state.stale);

    // 手柄模式：不上报手指/骨骼输入，角色交给真实控制器。
    //
    // 但姿态必须继续推送：GetPose() 在手柄模式下返回 deviceIsConnected=false，
    // SteamVR 只有收到这次推送才会把设备从"已启用"里摘掉。如果这里直接 return，
    // 姿态永远不会上报，SteamVR 会一直沿用最后一次的有效姿态，设备就一直显示已启用。
    if (!config_.steamvr.claim_hand_role)
    {
        vr::VRServerDriverHost()->TrackedDevicePoseUpdated(
            device_index_,
            GetPose(),
            sizeof(vr::DriverPose_t));
        return;
    }

    std::array<float, kFingerCount> bends {};
    for (std::size_t index = 0; index < kFingerCount; ++index)
    {
        bends[index] = static_cast<float>(hand_state.fingers[index].bend_smoothed);
    }

    // 调试回传：驱动实际弯曲值 → GUI 预览页（VRC 模式）
    PublishCurlsToPreview(bends);

    std::array<float, kFingerCount> effective_splays {};
    for (std::size_t index = 0; index < kFingerCount; ++index)
    {
        effective_splays[index] = static_cast<float>(hand_state.splay[index]);
    }

    std::array<float, kFingerCount> effective_bends = bends;
    const bool thumb_to_index_fallback =
        config_.steamvr.mirror_thumb_to_index && ShouldMirrorThumbToIndex(effective_bends);
    if (thumb_to_index_fallback)
    {
        effective_bends[1] = std::max(effective_bends[1], effective_bends[0]);
    }

    bool should_log_runtime = false;
    if (use_frame && frame.seq != last_logged_runtime_seq_)
    {
        if (hand_state.present != last_logged_runtime_present_)
        {
            should_log_runtime = true;
        }
        else
        {
            for (std::size_t index = 0; index < bends.size(); ++index)
            {
                if (std::abs(bends[index] - last_logged_runtime_bends_[index]) >= 0.10f)
                {
                    should_log_runtime = true;
                    break;
                }
            }
        }
    }

    if (should_log_runtime)
    {
        DriverLog(
            "OpenFinger %s runtime seq=%llu present=%d stale=%d bends=(%.3f, %.3f, %.3f, %.3f, %.3f) splays=(%.3f, %.3f, %.3f, %.3f, %.3f)",
            ToString(side_).data(),
            static_cast<unsigned long long>(frame.seq),
            hand_state.present ? 1 : 0,
            hand_state.stale ? 1 : 0,
            bends[0],
            bends[1],
            bends[2],
            bends[3],
            bends[4],
            effective_splays[0],
            effective_splays[1],
            effective_splays[2],
            effective_splays[3],
            effective_splays[4]);
    }

    if (use_frame)
    {
        if (hand_state.present)
        {
            last_runtime_present_ms_.store(static_cast<std::uint64_t>(GetTickCount64()), std::memory_order_relaxed);
        }
        last_logged_runtime_seq_ = frame.seq;
        last_logged_runtime_present_ = hand_state.present;
        last_logged_runtime_bends_ = bends;
    }

    if (thumb_to_index_fallback != last_thumb_to_index_fallback_)
    {
        DriverLog(
            "OpenFinger %s thumb->index compatibility fallback %s (thumb=%.3f index=%.3f middle=%.3f ring=%.3f pinky=%.3f)",
            ToString(side_).data(),
            thumb_to_index_fallback ? "enabled" : "disabled",
            bends[0],
            bends[1],
            bends[2],
            bends[3],
            bends[4]);
        last_thumb_to_index_fallback_ = thumb_to_index_fallback;
    }

    SubmitScalarComponent(kInput_IndexCurl, effective_bends[1]);
    SubmitScalarComponent(kInput_MiddleCurl, effective_bends[2]);
    SubmitScalarComponent(kInput_RingCurl, effective_bends[3]);
    SubmitScalarComponent(kInput_PinkyCurl, effective_bends[4]);

    const auto now = std::chrono::steady_clock::now();
    const bool forwarding_enabled = RefreshControllerForwardingSetting();
    ForwardedControllerState forwarded_state {};
    const bool has_forwarded_state = controller_receiver_ != nullptr && controller_receiver_->CopyLatestState(side_, &forwarded_state);
    const bool forwarded_usable = forwarding_enabled
        && has_forwarded_state
        && forwarded_state.connected
        && IsForwardedControllerStateFresh(forwarded_state, now, kForwardedControllerFreshFor);

    const bool joystick_usable = hand_state.present && !hand_state.stale && hand_state.joystick_available;
    const bool joystick_axis_enabled = joystick_usable && hand_state.joystick_axis_mode == 1;
    const float joystick_x = joystick_axis_enabled ? std::clamp(hand_state.joystick_x, -1.0f, 1.0f) : 0.0f;
    const float joystick_y = joystick_axis_enabled ? std::clamp(hand_state.joystick_y, -1.0f, 1.0f) : 0.0f;
    const bool joystick_click = joystick_usable && hand_state.joystick_click && hand_state.joystick_click_action == 1;
    const bool joystick_touch = joystick_axis_enabled
        && (hand_state.joystick_touch || std::abs(joystick_x) >= 0.15f || std::abs(joystick_y) >= 0.15f);
    const bool a_click = joystick_usable && hand_state.joystick_click && hand_state.joystick_click_action == 2;
    const bool b_click = joystick_usable && hand_state.joystick_click && hand_state.joystick_click_action == 3;
    const bool grip_click = joystick_usable && hand_state.joystick_click && hand_state.joystick_click_action == 4;
    const bool system_click = joystick_usable && hand_state.joystick_click && hand_state.joystick_click_action == 5;
    const bool runtime_trigger_click = hand_state.virtual_buttons.trigger_click;
    const bool runtime_grip_click = hand_state.virtual_buttons.grip_click || grip_click;
    const bool runtime_primary_click = hand_state.virtual_buttons.primary_click || a_click;
    const bool runtime_secondary_click = hand_state.virtual_buttons.secondary_click || b_click;
    const bool runtime_system_click = hand_state.virtual_buttons.system_click || system_click;

    const float forwarded_trigger_value = forwarded_usable ? std::clamp(forwarded_state.trigger_value, 0.0f, 1.0f) : 0.0f;
    const float forwarded_grip_value = forwarded_usable ? std::clamp(forwarded_state.grip_value, 0.0f, 1.0f) : 0.0f;
    const float final_trigger_value = std::max(runtime_trigger_click ? 1.0f : 0.0f, forwarded_trigger_value);
    const float final_grip_value = std::max(runtime_grip_click ? 1.0f : 0.0f, forwarded_grip_value);
    const bool final_system_click = runtime_system_click || (forwarded_usable && forwarded_state.system_click);
    const bool final_system_touch = final_system_click || (forwarded_usable && forwarded_state.system_touch);
    const bool final_primary_click = runtime_primary_click || (forwarded_usable && forwarded_state.a_click);
    const bool final_primary_touch = final_primary_click || (forwarded_usable && forwarded_state.a_touch);
    const bool final_secondary_click = runtime_secondary_click || (forwarded_usable && forwarded_state.b_click);
    const bool final_secondary_touch = final_secondary_click || (forwarded_usable && forwarded_state.b_touch);
    const bool final_trigger_click = runtime_trigger_click || (forwarded_usable && (forwarded_state.trigger_click || forwarded_trigger_value >= 0.75f));
    const bool final_trigger_touch = final_trigger_click || (forwarded_usable && (forwarded_state.trigger_touch || forwarded_trigger_value >= 0.05f));
    const bool final_grip_click = runtime_grip_click || (forwarded_usable && (forwarded_state.grip_click || forwarded_grip_value >= 0.75f));
    const bool final_grip_touch = final_grip_click || (forwarded_usable && (forwarded_state.grip_touch || forwarded_grip_value >= 0.05f));
    // 摇杆轴：手套自带的摇杆与"真实手柄转发进来的摇杆"合并，谁被推动就用谁。
    // 旧写法是"手套摇杆可用就完全忽略真实摇杆"，于是戴着手套时头显手柄的摇杆失效。
    const bool forwarded_joystick_deflected = forwarded_usable
        && (std::abs(forwarded_state.joystick_x) >= 0.15f || std::abs(forwarded_state.joystick_y) >= 0.15f);
    const bool glove_joystick_deflected =
        joystick_axis_enabled && (std::abs(joystick_x) >= 0.15f || std::abs(joystick_y) >= 0.15f);
    const bool use_forwarded_joystick =
        forwarded_usable && (forwarded_joystick_deflected || !glove_joystick_deflected);
    const float final_joystick_x = use_forwarded_joystick
        ? std::clamp(forwarded_state.joystick_x, -1.0f, 1.0f)
        : (joystick_axis_enabled ? joystick_x : 0.0f);
    const float final_joystick_y = use_forwarded_joystick
        ? std::clamp(forwarded_state.joystick_y, -1.0f, 1.0f)
        : (joystick_axis_enabled ? joystick_y : 0.0f);
    const bool final_joystick_click = joystick_click || (forwarded_usable && forwarded_state.joystick_click);
    const bool final_joystick_touch = joystick_touch
        || (forwarded_usable
            && (forwarded_state.joystick_touch
                || std::abs(forwarded_state.joystick_x) >= 0.15f
                || std::abs(forwarded_state.joystick_y) >= 0.15f));

    SubmitBooleanComponent(kInput_SystemClick, final_system_click);
    SubmitBooleanComponent(kInput_SystemTouch, final_system_touch);
    SubmitBooleanComponent(kInput_AClick, final_primary_click);
    SubmitBooleanComponent(kInput_ATouch, final_primary_touch);
    SubmitBooleanComponent(kInput_BClick, final_secondary_click);
    SubmitBooleanComponent(kInput_BTouch, final_secondary_touch);
    SubmitScalarComponent(kInput_TriggerValue, final_trigger_value);
    SubmitBooleanComponent(kInput_TriggerClick, final_trigger_click);
    SubmitBooleanComponent(kInput_TriggerTouch, final_trigger_touch);
    SubmitScalarComponent(kInput_GripValue, final_grip_value);
    SubmitScalarComponent(kInput_GripForce, final_grip_value);
    SubmitBooleanComponent(kInput_GripClick, final_grip_click);
    SubmitBooleanComponent(kInput_GripTouch, final_grip_touch);
    SubmitScalarComponent(kInput_JoystickX, final_joystick_x);
    SubmitScalarComponent(kInput_JoystickY, final_joystick_y);
    SubmitBooleanComponent(kInput_JoystickClick, final_joystick_click);
    SubmitBooleanComponent(kInput_JoystickTouch, final_joystick_touch);
    SubmitScalarComponent(kInput_ThumbstickX, final_joystick_x);
    SubmitScalarComponent(kInput_ThumbstickY, final_joystick_y);
    SubmitBooleanComponent(kInput_ThumbstickClick, final_joystick_click);
    SubmitBooleanComponent(kInput_ThumbstickTouch, final_joystick_touch);

    // 骨架每帧都提交：Valve 自己的驱动就是这个行为，而 SteamVR 的骨架输入是给应用
    // 按动作读取的（VRChat 就只读 /user/hand/*/input/skeleton/*）。之前为了省开销做的
    // "弯曲值不变就跳过上传"会让骨架长时间不刷新，SteamVR Home 仍能渲染缓存的姿态，
    // 但按动作读取骨架的应用可能拿不到更新。
    {
        vr::VRBoneTransform_t without_controller[HandSkeleton::kBoneCount];
        vr::VRBoneTransform_t with_controller[HandSkeleton::kBoneCount];
        HandSkeleton::Build(
            side_,
            effective_bends,
            effective_splays,
            config_.steamvr.wrist_rot_x_deg,
            config_.steamvr.wrist_rot_y_deg,
            config_.steamvr.wrist_rot_z_deg,
            without_controller);
        std::copy(without_controller, without_controller + HandSkeleton::kBoneCount, with_controller);
        if (skeleton_dump_pending_)
        {
            skeleton_dump_pending_ = false;
            DumpSkeletonOnce(side_, without_controller);
        }

        const vr::EVRInputError without_error = vr::VRDriverInput()->UpdateSkeletonComponent(
            input_handles_[kInput_Skeleton],
            vr::VRSkeletalMotionRange_WithoutController,
            without_controller,
            HandSkeleton::kBoneCount);
        if (without_error != vr::VRInputError_None)
        {
            LogInputError("UpdateSkeletonComponent WithoutController", without_error);
        }

        const vr::EVRInputError with_controller_error = vr::VRDriverInput()->UpdateSkeletonComponent(
            input_handles_[kInput_Skeleton],
            vr::VRSkeletalMotionRange_WithController,
            with_controller,
            HandSkeleton::kBoneCount);
        if (with_controller_error != vr::VRInputError_None)
        {
            LogInputError("UpdateSkeletonComponent WithController", with_controller_error);
        }
    }

    vr::VRServerDriverHost()->TrackedDevicePoseUpdated(device_index_, GetPose(), sizeof(vr::DriverPose_t));
}

bool OpenFingerHandDevice::RefreshControllerForwardingSetting()
{
    const auto now = std::chrono::steady_clock::now();
    if (last_settings_poll_.time_since_epoch().count() != 0 && (now - last_settings_poll_) < kSettingsPollInterval)
    {
        return controller_forwarding_enabled_;
    }

    last_settings_poll_ = now;

    vr::EVRSettingsError error = vr::VRSettingsError_None;
    const bool enabled = vr::VRSettings()->GetBool(kSettingsSection, kSettingsForwardControllerInputs, &error);
    if (error == vr::VRSettingsError_None)
    {
        controller_forwarding_enabled_ = enabled;
    }
    else if (error != vr::VRSettingsError_UnsetSettingHasNoDefault)
    {
        if (error != last_settings_error_)
        {
            DriverLog(
                "OpenFinger settings read failed for %s/%s: %s",
                kSettingsSection,
                kSettingsForwardControllerInputs,
                vr::VRSettings()->GetSettingsErrorNameFromEnum(error));
        }
    }

    last_settings_error_ = error;
    MaybeLaunchFingerTestWindow();
    return controller_forwarding_enabled_;
}

void OpenFingerHandDevice::UpdateControllerComponents(
    const ForwardedControllerState& forwarded_state,
    bool forwarding_enabled,
    std::chrono::steady_clock::time_point now)
{
    const bool usable = forwarding_enabled
        && forwarded_state.connected
        && IsForwardedControllerStateFresh(forwarded_state, now, kForwardedControllerFreshFor);

    SubmitBooleanComponent(kInput_SystemClick, usable && forwarded_state.system_click);
    SubmitBooleanComponent(kInput_SystemTouch, usable && forwarded_state.system_touch);
    SubmitBooleanComponent(kInput_AClick, usable && forwarded_state.a_click);
    SubmitBooleanComponent(kInput_ATouch, usable && forwarded_state.a_touch);
    SubmitBooleanComponent(kInput_BClick, usable && forwarded_state.b_click);
    SubmitBooleanComponent(kInput_BTouch, usable && forwarded_state.b_touch);
    SubmitScalarComponent(kInput_TriggerValue, usable ? std::clamp(forwarded_state.trigger_value, 0.0f, 1.0f) : 0.0f);
    SubmitBooleanComponent(kInput_TriggerClick, usable && (forwarded_state.trigger_click || forwarded_state.trigger_value >= 0.75f));
    SubmitBooleanComponent(kInput_TriggerTouch, usable && (forwarded_state.trigger_touch || forwarded_state.trigger_value >= 0.05f));
    SubmitScalarComponent(kInput_GripValue, usable ? std::clamp(forwarded_state.grip_value, 0.0f, 1.0f) : 0.0f);
    SubmitScalarComponent(kInput_GripForce, usable ? std::clamp(forwarded_state.grip_value, 0.0f, 1.0f) : 0.0f);
    SubmitBooleanComponent(kInput_GripClick, usable && (forwarded_state.grip_click || forwarded_state.grip_value >= 0.75f));
    SubmitBooleanComponent(kInput_GripTouch, usable && (forwarded_state.grip_touch || forwarded_state.grip_value >= 0.05f));
    SubmitScalarComponent(kInput_JoystickX, usable ? std::clamp(forwarded_state.joystick_x, -1.0f, 1.0f) : 0.0f);
    SubmitScalarComponent(kInput_JoystickY, usable ? std::clamp(forwarded_state.joystick_y, -1.0f, 1.0f) : 0.0f);
    SubmitBooleanComponent(kInput_JoystickClick, usable && forwarded_state.joystick_click);
    SubmitBooleanComponent(
        kInput_JoystickTouch,
        usable
            && (forwarded_state.joystick_touch
                || std::abs(forwarded_state.joystick_x) >= 0.15f
                || std::abs(forwarded_state.joystick_y) >= 0.15f));
    SubmitScalarComponent(kInput_ThumbstickX, usable ? std::clamp(forwarded_state.joystick_x, -1.0f, 1.0f) : 0.0f);
    SubmitScalarComponent(kInput_ThumbstickY, usable ? std::clamp(forwarded_state.joystick_y, -1.0f, 1.0f) : 0.0f);
    SubmitBooleanComponent(kInput_ThumbstickClick, usable && forwarded_state.joystick_click);
    SubmitBooleanComponent(
        kInput_ThumbstickTouch,
        usable
            && (forwarded_state.joystick_touch
                || std::abs(forwarded_state.joystick_x) >= 0.15f
                || std::abs(forwarded_state.joystick_y) >= 0.15f));
}

void OpenFingerHandDevice::SubmitBooleanComponent(InputHandleId handle, bool value)
{
    if (last_boolean_submitted_[handle] && last_boolean_values_[handle] == value)
    {
        return;
    }

    const auto error = vr::VRDriverInput()->UpdateBooleanComponent(input_handles_[handle], value, 0.0);
    if (error != vr::VRInputError_None)
    {
        LogInputError("UpdateBooleanComponent", error);
        return;
    }

    last_boolean_submitted_[handle] = true;
    last_boolean_values_[handle] = value;
}

void OpenFingerHandDevice::SubmitScalarComponent(InputHandleId handle, float value)
{
    if (last_scalar_submitted_[handle]
        && std::abs(last_scalar_values_[handle] - value) <= kScalarChangeEpsilon)
    {
        return;
    }

    const auto error = vr::VRDriverInput()->UpdateScalarComponent(input_handles_[handle], value, 0.0);
    if (error != vr::VRInputError_None)
    {
        LogInputError("UpdateScalarComponent", error);
        return;
    }

    last_scalar_submitted_[handle] = true;
    last_scalar_values_[handle] = value;
}

void OpenFingerHandDevice::ResetSubmittedInputCache(){
    last_scalar_values_.fill(0.0f);
    last_scalar_submitted_.fill(false);
    last_boolean_values_.fill(false);
    last_boolean_submitted_.fill(false);
    skeleton_submitted_ = false;
    last_skeleton_bends_.fill(0.0f);
}

bool OpenFingerHandDevice::DetermineControllerRoleClaim(bool gloves_streaming)
{
    // 总开关：不申请手部角色时，始终以"空闲"优先级参与，角色留给真实控制器。
    if (!config_.steamvr.claim_hand_role)
    {
        return false;
    }

    // 方案 A：角色完全跟随"设备是否连上"。
    // 有实时数据（present=1 且不 stale）才抢占；设备断开后自动降为"空闲"优先级，
    // 把左右手让回真实控制器，但不会 OptOut，所以重新连上后还能再抢回来。
    const std::uint64_t now = GetTickCount64();
    if (gloves_streaming)
    {
        last_gloves_streaming_ms_.store(now, std::memory_order_relaxed);
        return true;
    }

    const std::uint64_t last_streaming = last_gloves_streaming_ms_.load(std::memory_order_relaxed);
    return last_streaming != 0 && (now - last_streaming) < kControllerRoleReleaseDelayMs;
}

void OpenFingerHandDevice::ApplySteamVrConfig(const SteamVrConfig& steamvr_config)
{
    const bool claim_hand_role = config_.steamvr.claim_hand_role;
    const bool yield_without_gloves = config_.steamvr.yield_controller_role_without_gloves;

    // 整段覆盖：之前只比较几个字段，mirror_thumb_to_index 这类改了不生效。
    config_.steamvr = steamvr_config;

    if (claim_hand_role == config_.steamvr.claim_hand_role
        && yield_without_gloves == config_.steamvr.yield_controller_role_without_gloves)
    {
        return;
    }

    // 让下一次 UpdateControllerRolePriority 重新计算并写入手部角色选择优先级。
    controller_role_state_known_ = false;
    // 模式切换后重新打一次骨骼，方便对照"手套 / 手柄"两种状态。
    skeleton_dump_pending_ = true;
    DriverLog(
        "OpenFinger %s hand role mode -> %s (claim_hand_role=%d, yield_without_gloves=%d, provider reload)",
        ToString(side_).data(),
        config_.steamvr.claim_hand_role ? "gloves" : "controller",
        config_.steamvr.claim_hand_role ? 1 : 0,
        config_.steamvr.yield_controller_role_without_gloves ? 1 : 0);
}

void OpenFingerHandDevice::UpdateControllerRolePriority(bool gloves_streaming)
{
    if (property_container_ == vr::k_ulInvalidPropertyContainer)
    {
        return;
    }

    const bool claimed = DetermineControllerRoleClaim(gloves_streaming);
    if (controller_role_state_known_ && controller_role_claimed_ == claimed)
    {
        return;
    }

    vr::VRProperties()->SetInt32Property(
        property_container_,
        vr::Prop_ControllerHandSelectionPriority_Int32,
        claimed ? kOpenFingerHandSelectionPriority : kOpenFingerIdleHandSelectionPriority);

    // 注意：这里**不要**把 Prop_ControllerRoleHint_Int32 改成 TrackedControllerRole_OptOut。
    // 试过：OptOut 会让 SteamVR 把本设备永久排除在左右手选择之外，切回"手套"时无法重新获得角色，
    // 表现为切换功能失效。只调整"手部选择优先级"即可双向切换。
    controller_role_claimed_ = claimed;
    controller_role_state_known_ = true;

    DriverLog(
        "OpenFinger %s %s left/right hand role",
        ToString(side_).data(),
        claimed ? "claimed" : "released to the real controller");
}

void OpenFingerHandDevice::SubmitPoseComponent(InputHandleId handle)
{
    static const vr::HmdMatrix34_t identity = IdentityPoseOffset();
    const auto error = vr::VRDriverInput()->UpdatePoseComponent(input_handles_[handle], &identity, 0.0);
    if (error != vr::VRInputError_None)
    {
        LogInputError("UpdatePoseComponent", error);
    }
}

void OpenFingerHandDevice::LogInputError(const char* label, vr::EVRInputError error)
{
    DriverLog("%s %s failed with EVRInputError=%d", ToString(side_).data(), label, static_cast<int>(error));
}

// 把关键骨骼的局部位姿打进日志（每个模式只在第一帧打一次）。
// 用来对照：手套模式（我们的骨架）vs 手柄模式（PICO 的手），以及左手 vs 右手。
void OpenFingerHandDevice::DumpSkeletonOnce(HandSide side, const vr::VRBoneTransform_t* bones)
{
    if (bones == nullptr)
    {
        return;
    }

    struct BoneProbe
    {
        int index;
        const char* name;
    };

    static const BoneProbe probes[] = {
        { eBone_Wrist, "wrist" },
        { eBone_Thumb0, "thumb0" },
        { eBone_IndexFinger0, "index0" },
        { eBone_IndexFinger1, "index1" },
        { eBone_IndexFinger3, "index3" },
        { eBone_MiddleFinger0, "middle0" },
        { eBone_PinkyFinger0, "pinky0" },
    };

    DriverLog("OpenFinger %s skeleton dump (local bone transforms)", ToString(side).data());
    for (const auto& probe : probes)
    {
        const vr::VRBoneTransform_t& bone = bones[probe.index];
        DriverLog(
            "  %-8s pos=(%.4f, %.4f, %.4f) quat=(%.4f, %.4f, %.4f, %.4f)",
            probe.name,
            bone.position.v[0], bone.position.v[1], bone.position.v[2],
            bone.orientation.w, bone.orientation.x, bone.orientation.y, bone.orientation.z);
    }
}

} // namespace openfinger
