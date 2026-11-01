from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")

anchor = 'SetPinnedStatusLine($"已写入左右手角色：{role}（未改动 Wi-Fi / 引脚）。", 6);'
if t.count(anchor) != 1:
    raise SystemExit("anchor count=" + str(t.count(anchor)))

# 取该行前面的缩进
idx = t.index(anchor)
line_start = t.rfind("\n", 0, idx) + 1
indent = t[line_start:idx]

# 在它前面插入持久化逻辑（用同样的 4 空格基础缩进）
base = indent[:-4] if indent.endswith("    ") else indent
insert = (
    indent + "// 同步写回本地设备记录并落盘；否则设备列表每 3 秒刷新一次，\n"
    + indent + "// 会按旧记录重新渲染，看起来像\"改完又恢复\"。\n"
    + indent + "var roleTarget = _vm.SelectedDevice;\n"
    + indent + "if (roleTarget is not null)\n"
    + indent + "{\n"
    + indent + "    roleTarget.Role = role;\n"
    + indent + "    if (PersistDeviceRole(roleTarget, role))\n"
    + indent + "    {\n"
    + indent + "        _configStore.Save(_config);\n"
    + indent + "    }\n"
    + indent + "}\n\n"
)
t = t[:line_start] + insert + t[line_start:]
p.write_text(t, encoding="utf-8")
print("patched: 角色写入后持久化")
