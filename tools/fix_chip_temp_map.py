from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")

# 1) 所有 DiscoveryDevice 初始化处补 ChipTempC
init_old = "BatteryMillivolts = status.BatteryMillivolts,"
init_new = "BatteryMillivolts = status.BatteryMillivolts,\n                        ChipTempC = status.ChipTempC,"
n_init = t.count(init_old)
print("初始化处数量:", n_init)
t = t.replace(init_old, init_new)

# 2) existing 更新处补 ChipTempC（紧跟在 ReportHz 之后）
upd_old = """            if (status.ReportHz > 0 && existing.ReportHz != status.ReportHz)
            {
                existing.ReportHz = status.ReportHz;
                changed = true;
            }"""
upd_new = upd_old + """

            if (existing.ChipTempC != status.ChipTempC)
            {
                existing.ChipTempC = status.ChipTempC;
                changed = true;
            }"""
n_upd = t.count(upd_old)
print("更新处数量:", n_upd)
t = t.replace(upd_old, upd_new)

p.write_text(t, encoding="utf-8")
print("done")
