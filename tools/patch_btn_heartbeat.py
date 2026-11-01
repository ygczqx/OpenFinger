"""Expose the button pin config + live pin levels in the UDP heartbeat so it can be
inspected without relying on the USB serial console."""
import re
from pathlib import Path

p = Path(__file__).resolve().parents[1] / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")

if '"button_flags"' in t:
    print("already patched")
    raise SystemExit(0)

# find the heartbeat JSON line that emits joystick_sw_pin
m = re.search(r'[^\n]*"joystick_sw_pin"[^\n]*\n', t)
if not m:
    raise SystemExit("heartbeat line not found")
line = m.group(0)
print("anchor:", line.strip()[:120])

# The heartbeat is a single stream of << chunks; append our keys right after that line.
insert = (
    '    << ",\\"button_system_pin\\":" << buttonSystemPin\n'
    '    << ",\\"button_a_pin\\":" << buttonAPin\n'
    '    << ",\\"button_b_pin\\":" << buttonBPin\n'
    '    << ",\\"button_levels\\":\\""\n'
    '    << (buttonSystemPin >= 0 ? digitalRead(buttonSystemPin) : -1)\n'
    '    << (buttonAPin >= 0 ? digitalRead(buttonAPin) : -1)\n'
    '    << (buttonBPin >= 0 ? digitalRead(buttonBPin) : -1)\n'
    '    << "\\",\\"button_flags\\":" << readButtonFlags()\n'
)
t = t[: m.end()] + insert + t[m.end():]
p.write_text(t, encoding="utf-8")
print("heartbeat patched")
