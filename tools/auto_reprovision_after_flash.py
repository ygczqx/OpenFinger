"""Auto re-provision Wi-Fi after a flash (flashing clears the saved NVS config).

The password is only kept in memory for this session: it is captured whenever the user
provisions from the devices page, then reused right after a flash.
"""
from pathlib import Path

p = Path(__file__).resolve().parents[1] / "src" / "OpenFinger.Control" / "MainWindow.Backend.cs"
t = p.read_text(encoding="utf-8")


def patch(old: str, new: str, label: str) -> None:
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 1) remember the password used for provisioning (session-only, never written to disk)
patch(
    "    private async Task SendProvisionAsync(string wifiPassword)\n    {\n",
    "    // 本次会话最近一次配网用过密码：刷写会清空设备 Wi-Fi 配置，刷完用它自动重新配网。\n"
    "    // 只存在内存里，不落盘。\n"
    "    private string _lastWifiPassword = string.Empty;\n"
    "\n"
    "    private async Task SendProvisionAsync(string wifiPassword)\n"
    "    {\n"
    "        if (!string.IsNullOrWhiteSpace(wifiPassword))\n"
    "        {\n"
    "            _lastWifiPassword = wifiPassword;\n"
    "        }\n",
    "remember-password",
)

# 2) after the flash, re-provision before waiting for the device
patch(
    "    private async Task WaitForDeviceAfterFlashAsync()\n    {\n"
    '        _vm.StatusLine = "刷写完成，等待设备重启并重新识别...";\n',
    "    private async Task WaitForDeviceAfterFlashAsync()\n    {\n"
    '        _vm.StatusLine = "刷写完成，等待设备重启并重新识别...";\n'
    "\n"
    "        // 刷写会清空设备保存的 Wi-Fi 配置；如果本次会话配过网，自动补发一次。\n"
    "        if (!string.IsNullOrWhiteSpace(_lastWifiPassword))\n"
    "        {\n"
    "            try\n"
    "            {\n"
    "                await SendProvisionAsync(_lastWifiPassword);\n"
    '                AppendFriendlyFirmwareLine("已自动重新写入 Wi-Fi 配置（刷写会清除该配置）。");\n'
    "            }\n"
    "            catch (Exception ex)\n"
    "            {\n"
    '                AppendFriendlyFirmwareLine($"自动重新配网失败: {ex.Message}");\n'
    "            }\n"
    "        }\n",
    "auto-provision",
)

p.write_text(t, encoding="utf-8")
print("done")
