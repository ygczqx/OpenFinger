from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")
old = '''        if (PersistDeviceRole(device, normalizedRole))
        {
            // 立即落盘：设备列表刷新时可能重新 Load 配置，不存盘就会把这次的修改丢掉。
            _configStore.Save(_config);

            // 同时通过 UDP 把角色写进设备（不需要 USB），设备心跳随后会回报新角色。
            SendUdpConfig(device, $"OFADC_CFG role={normalizedRole}");

            SetPinnedStatusLine($"已将 {device.DisplayName} 设置为{(normalizedRole == "left" ? "左手" : "右手")}。", 4);
        }
'''
new = '''        // 先把角色发给设备（UDP，不需要 USB）——不能依赖下面的持久化结果，
        // 否则 PersistDeviceRole 一旦返回 false 就整段跳过，设备永远收不到命令。
        SendUdpConfig(device, $"OFADC_CFG role={normalizedRole}");

        if (PersistDeviceRole(device, normalizedRole))
        {
            // 立即落盘：设备列表刷新时可能重新 Load 配置，不存盘就会把这次的修改丢掉。
            _configStore.Save(_config);
        }

        SetPinnedStatusLine($"已将 {device.DisplayName} 设置为{(normalizedRole == "left" ? "左手" : "右手")}。", 4);
'''
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: UDP 发送改为无条件执行")
