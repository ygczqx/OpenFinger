from pathlib import Path

# 1) 页面事件层加日志
p = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml.cs")
t = p.read_text(encoding="utf-8")
old = '''        var device = ResolveDevice(sender);
        if (device is not null)
        {
            owner.NotifyRoleEdited(device);
        }
'''
new = '''        var device = ResolveDevice(sender);
        MainWindow.DebugLog("role", $"OnDeviceRoleChanged: comboBox.SelectedValue={comboBox.SelectedValue}, device={(device?.DisplayName ?? "<null>")}, device.Role={device?.Role}");
        if (device is not null)
        {
            owner.NotifyRoleEdited(device);
        }
'''
if t.count(old) != 1:
    raise SystemExit("page anchor count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: DevicesPage 日志")

# 2) 后端加日志 + DebugLog 方法
b = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = b.read_text(encoding="utf-8")
old2 = '''        // 先把角色发给设备（UDP，不需要 USB）——不能依赖下面的持久化结果，
        // 否则 PersistDeviceRole 一旦返回 false 就整段跳过，设备永远收不到命令。
        SendUdpConfig(device, $"OFADC_CFG role={normalizedRole}");
'''
new2 = '''        DebugLog("role", $"NotifyRoleEdited: device={device.DisplayName}, 输入 role={device.Role}, 归一化={normalizedRole}, StaIp={device.StaIp}");

        // 先把角色发给设备（UDP，不需要 USB）——不能依赖下面的持久化结果，
        // 否则 PersistDeviceRole 一旦返回 false 就整段跳过，设备永远收不到命令。
        SendUdpConfig(device, $"OFADC_CFG role={normalizedRole}");
'''
if t.count(old2) != 1:
    raise SystemExit("notify anchor count=" + str(t.count(old2)))
t = t.replace(old2, new2, 1)

# 持久化结果也记录
old3 = '''        if (PersistDeviceRole(device, normalizedRole))
        {
            // 立即落盘：设备列表刷新时可能重新 Load 配置，不存盘就会把这次的修改丢掉。
            _configStore.Save(_config);
        }
'''
new3 = '''        var persisted = PersistDeviceRole(device, normalizedRole);
        DebugLog("role", $"  PersistDeviceRole={persisted}");
        if (persisted)
        {
            _configStore.Save(_config);
            DebugLog("role", "  config saved");
        }
'''
if t.count(old3) != 1:
    raise SystemExit("persist anchor count=" + str(t.count(old3)))
t = t.replace(old3, new3, 1)

# DebugLog 方法
anchor = "    private string FindSavedRole(string? mac, string? name)"
helper = '''    /// <summary>临时诊断日志（定位角色保存问题用，问题解决后可删）。</summary>
    public static void DebugLog(string category, string message)
    {
        try
        {
            var dir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenFinger");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(dir, $"debug-{category}.log"),
                $"{DateTime.Now:HH:mm:ss.fff} {message}\\n");
        }
        catch
        {
        }
    }

'''
if t.count(anchor) != 1:
    raise SystemExit("anchor count=" + str(t.count(anchor)))
t = t.replace(anchor, helper + anchor, 1)

# SendUdpConfig 也记日志
old4 = '''            AppendFriendlyFirmwareLine($"UDP 配置已发送到 {device.StaIp}:39002 → {command}");'''
new4 = '''            DebugLog("role", $"  UDP 已发送到 {device.StaIp}:39002 → {command}");
            AppendFriendlyFirmwareLine($"UDP 配置已发送到 {device.StaIp}:39002 → {command}");'''
if t.count(old4) == 1:
    t = t.replace(old4, new4, 1)
    print("patched: SendUdpConfig 日志")

b.write_text(t, encoding="utf-8")
print("patched: Backend 日志 + DebugLog")
