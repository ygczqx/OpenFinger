#pragma once

#include "common/Config.h"
#include "common/ControllerBridgeReceiver.h"
#include "common/RuntimeFrameReceiver.h"
#include "driver/OpenFingerHandDevice.h"

#include <cstdint>
#include <memory>
#include <string>

#include "openvr_driver.h"

namespace openfinger
{

class OpenFingerServerProvider : public vr::IServerTrackedDeviceProvider
{
public:
    vr::EVRInitError Init(vr::IVRDriverContext* driver_context) override;
    void Cleanup() override;
    const char* const* GetInterfaceVersions() override;
    void RunFrame() override;
    bool ShouldBlockStandbyMode() override;
    void EnterStandby() override;
    void LeaveStandby() override;

private:
    // 配置热加载：RunFrame 每帧都会被 SteamVR 调用，即使设备被 Deactivate（手柄模式）
    // 也不会中断，所以放在这里而不是设备自己的 UpdateLoop 里。
    void ReloadConfigIfChanged();

    ConfigStore config_store_;
    RuntimeFrameReceiver runtime_receiver_;
    ControllerBridgeReceiver controller_receiver_;
    // 只有 GUI 报告该手已连接（runtime 帧 present=1）后才注册设备；
    // 避免 SteamVR 一启动就多出两只空的 OpenFinger 控制器。
    bool left_added_ { false };
    bool right_added_ { false };

    // 上一次已分发给设备的配置内容，用于判断 openfinger_config.json 是否变化。
    std::string last_config_content_;
    std::uint64_t last_config_check_ms_ { 0 };

    std::unique_ptr<OpenFingerHandDevice> left_hand_;
    std::unique_ptr<OpenFingerHandDevice> right_hand_;
};

} // namespace openfinger
