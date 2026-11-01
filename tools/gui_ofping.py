from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 周期刷新时给所有在线设备发心跳，让设备知道 GUI 还在
rep('''        _refreshTimer.Tick += async (_, _) => await RefreshDevicesAsync();''',
'''        _refreshTimer.Tick += async (_, _) =>
        {
            await RefreshDevicesAsync();
            PingDevices();
        };''',
    "刷新时发心跳")

# 2) 实现 PingDevices
rep('''    private bool SendUdpConfig(DeviceVm? device, string command, out string failureReason)''',
'''    /// <summary>
    /// 给所有在线设备发一个轻量心跳（OFPING）。
    /// 设备侧超过 15 秒收不到任何 GUI 包就会进入待机省电；GUI 打开时每 3 秒心跳一次，
    /// 设备就一直保持正常工作功率。
    /// </summary>
    private void PingDevices()
    {
        foreach (var device in _vm.Devices)
        {
            if (string.IsNullOrWhiteSpace(device.StaIp))
            {
                continue;
            }

            try
            {
                using var client = new System.Net.Sockets.UdpClient();
                var bytes = System.Text.Encoding.UTF8.GetBytes("OFPING\\n");
                client.Send(bytes, bytes.Length, device.StaIp, 39002);
            }
            catch
            {
                // 心跳失败无所谓，下一次再发
            }
        }
    }

    private bool SendUdpConfig(DeviceVm? device, string command, out string failureReason)''',
    "PingDevices 实现")

p.write_text(t, encoding="utf-8")
print("done")
