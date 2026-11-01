from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")
old = "var resolvedRole = NormalizeRoleForUi(heartbeat.Status.Role, FindSavedRole(heartbeat.Status.Mac, heartbeat.Status.Device));"
new = ("// 本地记录优先：左右手是由 GUI 决定的（设备只负责上报数据），\n"
       "        // 设备里存的是旧值，不能被它覆盖，否则界面上改了 10 秒后又会被心跳改回去。\n"
       "        var resolvedRole = NormalizeRoleForUi(FindSavedRole(heartbeat.Status.Mac, heartbeat.Status.Device), heartbeat.Status.Role);")
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: 本地角色优先于设备上报角色")
