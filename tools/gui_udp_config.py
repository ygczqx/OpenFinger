from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")

# 1) 新增 UDP 配置发送方法（插在 FindSavedRole 之前）
anchor = "    private string FindSavedRole(string? mac, string? name)"
helper = '''    /// <summary>
    /// 通过 UDP 把配置命令发给设备（端口 39002）。设备收到后走与串口完全相同的解析逻辑，
    /// 这样改左右手不需要插 USB。
    /// </summary>
    private void SendUdpConfig(DeviceVm? device, string command)
    {
        if (device is null || string.IsNullOrWhiteSpace(device.StaIp))
        {
            return;
        }

        try
        {
            using var client = new System.Net.Sockets.UdpClient();
            var bytes = System.Text.Encoding.UTF8.GetBytes(command + "\\n");
            client.Send(bytes, bytes.Length, device.StaIp, 39002);
            AppendFriendlyFirmwareLine($"UDP 配置已发送到 {device.StaIp}:39002 → {command}");
        }
        catch (Exception ex)
        {
            SetPinnedStatusLine($"UDP 配置发送失败: {ex.Message}", 8);
        }
    }

'''
if t.count(anchor) != 1:
    raise SystemExit("anchor count=" + str(t.count(anchor)))
t = t.replace(anchor, helper + anchor, 1)

# 2) 改角色时通过 UDP 下发
old = '''        if (PersistDeviceRole(device, normalizedRole))
        {
            // 立即落盘：设备列表刷新时可能重新 Load 配置，不存盘就会把这次的修改丢掉。
            _configStore.Save(_config);
            SetPinnedStatusLine($"已将 {device.DisplayName} 设置为{(normalizedRole == "left" ? "左手" : "右手")}。", 4);
        }
'''
new = '''        if (PersistDeviceRole(device, normalizedRole))
        {
            // 立即落盘：设备列表刷新时可能重新 Load 配置，不存盘就会把这次的修改丢掉。
            _configStore.Save(_config);

            // 同时通过 UDP 把角色写进设备（不需要 USB），设备心跳随后会回报新角色。
            SendUdpConfig(device, $"OFADC_CFG role={normalizedRole}");

            SetPinnedStatusLine($"已将 {device.DisplayName} 设置为{(normalizedRole == "left" ? "左手" : "右手")}。", 4);
        }
'''
if t.count(old) != 1:
    raise SystemExit("notify count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: 角色修改通过 UDP 下发到设备")
