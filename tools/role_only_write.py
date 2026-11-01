"""Device card's "写入配置" should only write the left/right role, not the full Wi-Fi config."""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
BACK = ROOT / "src" / "OpenFinger.Control" / "MainWindow.Backend.cs"
PAGE = ROOT / "src" / "OpenFinger.Control" / "Pages" / "DevicesPage.xaml.cs"


def patch(path: Path, old: str, new: str, label: str) -> None:
    t = path.read_text(encoding="utf-8")
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    path.write_text(t.replace(old, new, 1), encoding="utf-8")
    print("patched:", label)


# 1) new backend method: role only
patch(
    BACK,
    "    public async Task ProvisionSelectedDeviceAsync(string wifiPassword)\n",
    "    /// <summary>\n"
    "    /// 只写入左右手角色（不动 Wi-Fi / 引脚），供设备卡片上的\"写入配置\"使用。\n"
    "    /// </summary>\n"
    "    public async Task ApplySelectedDeviceRoleAsync()\n"
    "    {\n"
    "        try\n"
    "        {\n"
    "            var port = _vm.FirmwarePort;\n"
    "            if (string.IsNullOrWhiteSpace(port))\n"
    "            {\n"
    "                SetPinnedStatusLine(\"没有可用的设备串口，无法写入左右手角色。\", 6);\n"
    "                return;\n"
    "            }\n"
    "\n"
    "            var role = string.IsNullOrWhiteSpace(_vm.Role) ? _vm.SelectedDevice?.Role : _vm.Role;\n"
    "            role = string.IsNullOrWhiteSpace(role) ? \"unknown\" : role.Trim().ToLowerInvariant();\n"
    "            await FirmwareRuntimeTools.SendSerialCommandAsync(port, FirmwareRuntimeTools.BuildRoleCommand(role));\n"
    "            SetPinnedStatusLine($\"已写入左右手角色：{role}（未改动 Wi-Fi / 引脚）。\", 6);\n"
    "        }\n"
    "        catch (Exception ex)\n"
    "        {\n"
    "            SetPinnedStatusLine($\"写入左右手角色失败: {ex.Message}\", 8);\n"
    "        }\n"
    "    }\n"
    "\n"
    "    public async Task ProvisionSelectedDeviceAsync(string wifiPassword)\n",
    "backend-method",
)

# 2) card button uses the role-only path
patch(
    PAGE,
    "        owner.SelectDevice(device);\n"
    "        await owner.ProvisionSelectedDeviceAsync(WifiPasswordTextBox.Text);\n",
    "        owner.SelectDevice(device);\n"
    "        // 卡片上的\"写入配置\"只改左右手角色，不需要 Wi-Fi 密码。\n"
    "        await owner.ApplySelectedDeviceRoleAsync();\n",
    "card-button",
)

print("done")
