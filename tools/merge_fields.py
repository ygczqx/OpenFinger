from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) MergeDevices 里补全所有字段（逐字段合并，新值有效才覆盖）
rep('''            existing.ReportHz = device.ReportHz > 0 ? device.ReportHz : existing.ReportHz;''',
'''            existing.ReportHz = device.ReportHz > 0 ? device.ReportHz : existing.ReportHz;
            // 逐字段合并：原先只合并了部分字段，导致「某条链路先到」时温度/电量/引脚全丢
            existing.ThumbPin = device.ThumbPin;
            existing.IndexPin = device.IndexPin;
            existing.MiddlePin = device.MiddlePin;
            existing.RingPin = device.RingPin;
            existing.PinkyPin = device.PinkyPin;
            existing.JoystickVrxPin = device.JoystickVrxPin;
            existing.JoystickVryPin = device.JoystickVryPin;
            existing.JoystickSwPin = device.JoystickSwPin;
            if (device.BatteryAvailable || device.BatteryMillivolts > 0 || device.BatteryPercent >= 0)
            {
                existing.BatteryAvailable = device.BatteryAvailable;
                existing.BatteryPercent = device.BatteryPercent;
                existing.BatteryMillivolts = device.BatteryMillivolts;
                existing.BatteryChargingKnown = device.BatteryChargingKnown;
                existing.BatteryCharging = device.BatteryCharging;
            }

            if (device.ChipTempC > 0)
            {
                existing.ChipTempC = device.ChipTempC;
            }''',
    "MergeDevices 字段合并")

# 2) Merge 之后再用最近心跳补全一次（兜底：任何路径先到都能补齐）
rep('''        foreach (var item in merged.Values)
        {
            item.Online = item.WifiConnected || item.WifiActive || item.UsbConnected;
        }

        return merged.Values.ToList();''',
'''        foreach (var item in merged.Values)
        {
            item.Online = item.WifiConnected || item.WifiActive || item.UsbConnected;
        }

        return merged.Values.ToList();''',
    "占位（保持）")

p.write_text(t, encoding="utf-8")
print("done")
