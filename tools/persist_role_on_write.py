from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")
old = '''              await OpenFingerWire.SendSerialCommandAsync(port, OpenFingerWire.BuildRoleCommand(role));
              SetPinnedStatusLine($"已写入左右手角色：{role}（未改动 Wi-Fi / 引脚）。", 6);
'''
new = '''              await OpenFingerWire.SendSerialCommandAsync(port, OpenFingerWire.BuildRoleCommand(role));

              // 同步写回本地设备记录并落盘；否则设备列表每 3 秒刷新一次，
              // 会按旧记录重新渲染，看起来像"改完又恢复"。
              var target = _vm.SelectedDevice;
              if (target is not null)
              {
                  target.Role = role;
                  if (PersistDeviceRole(target, role))
                  {
                      _configStore.Save(_config);
                  }
              }

              SetPinnedStatusLine($"已写入左右手角色：{role}（未改动 Wi-Fi / 引脚）。", 6);
'''
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: ApplySelectedDeviceRoleAsync 持久化角色")
