from pathlib import Path

# 1) 后端：角色写入改成接收具体设备，避免依赖 _vm.Role（会被 SelectDevice 覆盖）
b = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = b.read_text(encoding="utf-8")
old_sig = "    public async Task ApplySelectedDeviceRoleAsync()"
new_sig = "    public async Task ApplySelectedDeviceRoleAsync(DeviceVm? device = null)"
if t.count(old_sig) != 1:
    raise SystemExit("sig count=" + str(t.count(old_sig)))
t = t.replace(old_sig, new_sig, 1)

old_role = 'var role = string.IsNullOrWhiteSpace(_vm.Role) ? _vm.SelectedDevice?.Role : _vm.Role;'
new_role = 'var source = device ?? _vm.SelectedDevice;\n            var role = string.IsNullOrWhiteSpace(source?.Role) ? _vm.Role : source!.Role;'
if t.count(old_role) != 1:
    raise SystemExit("role count=" + str(t.count(old_role)))
t = t.replace(old_role, new_role, 1)

old_target = "            var roleTarget = _vm.SelectedDevice;"
new_target = "            var roleTarget = source;"
if t.count(old_target) != 1:
    raise SystemExit("target count=" + str(t.count(old_target)))
t = t.replace(old_target, new_target, 1)
b.write_text(t, encoding="utf-8")
print("patched: ApplySelectedDeviceRoleAsync(device)")

# 2) 卡片按钮：把设备传进去
p = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml.cs")
t = p.read_text(encoding="utf-8")
old = """        owner.SelectDevice(device);
        // 卡片上的\"写入配置\"只改左右手角色，不需要 Wi-Fi 密码。
        await owner.ApplySelectedDeviceRoleAsync();"""
new = """        owner.SelectDevice(device);
        // 卡片上的\"写入配置\"只改左右手角色，不需要 Wi-Fi 密码。
        // 显式传入这张卡片对应的设备，避免用到被 SelectDevice 覆盖后的全局角色。
        await owner.ApplySelectedDeviceRoleAsync(device);"""
if t.count(old) != 1:
    raise SystemExit("page count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: DevicesPage 传入 device")
