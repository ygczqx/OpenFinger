"""The pre-write status probe must not abort the config write.

Observed: "选择不使用摇杆轴" never reached the device because
ApplyRuntimeFirmwareConfigAsync first waits for an OFSTATUS reply, which times out
(the device->PC serial direction is unreliable), so the OFADC_CFG was never sent.
"""
from pathlib import Path

p = Path(__file__).resolve().parents[1] / "src" / "OpenFinger.Control" / "MainWindow.Backend.cs"
t = p.read_text(encoding="utf-8")

old = """        AppendFriendlyFirmwareLine("正在应用回报率、手型和 GPIO 预设...");
        var readyPort = await WaitForFirmwarePortReadyAsync(_vm.FirmwarePort, TimeSpan.FromSeconds(10));
        await SendRuntimeConfigWithRetryAsync(readyPort, command);
        _vm.FirmwarePort = readyPort;
"""
new = """        AppendFriendlyFirmwareLine("正在应用回报率、手型和 GPIO 预设...");

        // 发送前会探测一次设备状态，但"设备不回 OFSTATUS"绝不能成为不写配置的理由：
        // 命令是单向的（PC -> 设备），探测失败时直接用当前端口照发。
        var readyPort = _vm.FirmwarePort;
        try
        {
            readyPort = await WaitForFirmwarePortReadyAsync(_vm.FirmwarePort, TimeSpan.FromSeconds(10));
        }
        catch (Exception ex)
        {
            AppendFriendlyFirmwareLine($"设备未回应答，仍按当前端口写入配置: {ex.Message}");
            if (string.IsNullOrWhiteSpace(readyPort))
            {
                throw;
            }
        }

        await SendRuntimeConfigWithRetryAsync(readyPort, command);
        _vm.FirmwarePort = readyPort;
"""
if t.count(old) != 1:
    raise SystemExit(f"anchor count={t.count(old)}")
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("config write no longer depends on the status probe")
