from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")
old = '        SendUdpConfig(device, $"OFADC_CFG haptic_duty={duty}&haptic_pulse_ms={pulseMs}");'
new = '        SendUdpConfig(device, $"OFADC_CFG haptic_duty={duty}&haptic_pulse_ms={pulseMs}", out _);'
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: SendUdpConfig 补 out 参数")
