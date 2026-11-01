"""Do not let a failed post-flash status wait skip the runtime config write.

Order now: flash -> (best-effort) wait for port -> write OFADC_CFG -> verify.
A status timeout is downgraded to a warning so pins/report-rate always get applied.
"""
from pathlib import Path

p = Path(__file__).resolve().parents[1] / "src" / "OpenFinger.Control" / "MainWindow.Backend.cs"
t = p.read_text(encoding="utf-8")

old = """            AppendFriendlyFirmwareLine("固件写入完成，等待设备重启...");
            await WaitForDeviceAfterFlashAsync();

            if (ShouldSkipPostFlashRuntimeConfig(package, firmwareConfig))
            {
                AppendFriendlyFirmwareLine("当前选择与 S3 内置固件默认值一致，已跳过刷后运行配置写入。");
            }
            else
            {
                SetFirmwareBusy(true, "正在写入设备运行配置...");
                await ApplyRuntimeFirmwareConfigAsync(firmwareConfig);
            }
"""
new = """            AppendFriendlyFirmwareLine("固件写入完成，等待设备重启...");
            // 这一步只是"等串口回来"，失败不代表固件没刷进去；绝不能因为它失败就跳过运行配置写入。
            try
            {
                await WaitForDeviceAfterFlashAsync();
            }
            catch (Exception ex)
            {
                AppendFriendlyFirmwareLine($"未在预期时间内读到设备状态（继续写入运行配置）: {ex.Message}");
            }

            if (ShouldSkipPostFlashRuntimeConfig(package, firmwareConfig))
            {
                AppendFriendlyFirmwareLine("当前选择与 S3 内置固件默认值一致，已跳过刷后运行配置写入。");
            }
            else
            {
                SetFirmwareBusy(true, "正在写入设备运行配置...");
                try
                {
                    await ApplyRuntimeFirmwareConfigAsync(firmwareConfig);
                }
                catch (Exception ex)
                {
                    AppendFriendlyFirmwareLine($"写入运行配置失败（固件本身已刷入）: {ex.Message}");
                }
            }
"""
if t.count(old) != 1:
    raise SystemExit(f"anchor count={t.count(old)}")
t = t.replace(old, new, 1)

p.write_text(t, encoding="utf-8")
print("flash order patched")
