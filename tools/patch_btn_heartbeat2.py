"""Add button diagnostics to the device heartbeat (statusJson), precisely in statusJson()."""
from pathlib import Path

p = Path(__file__).resolve().parents[1] / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")

if '"button_flags"' in t:
    print("already patched")
    raise SystemExit(0)

anchor = '  json += ",\\"battery_charge_pin\\":" + String(batteryChargePin);\n'
if t.count(anchor) != 1:
    raise SystemExit(f"anchor count={t.count(anchor)}")

addition = (
    '  json += ",\\"battery_charge_pin\\":" + String(batteryChargePin);\n'
    '  json += ",\\"button_system_pin\\":" + String(buttonSystemPin);\n'
    '  json += ",\\"button_a_pin\\":" + String(buttonAPin);\n'
    '  json += ",\\"button_b_pin\\":" + String(buttonBPin);\n'
    '  json += ",\\"button_levels\\":\\""\n'
    '    + String(buttonSystemPin >= 0 ? digitalRead(buttonSystemPin) : -1)\n'
    '    + String(buttonAPin >= 0 ? digitalRead(buttonAPin) : -1)\n'
    '    + String(buttonBPin >= 0 ? digitalRead(buttonBPin) : -1) + "\\"";\n'
    '  json += ",\\"button_flags\\":" + String(readButtonFlags());\n'
)
p.write_text(t.replace(anchor, addition, 1), encoding="utf-8")
print("statusJson patched")
