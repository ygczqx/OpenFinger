"""Revert the misplaced heartbeat insertion (it landed inside applyAdcConfig)."""
from pathlib import Path

p = Path(__file__).resolve().parents[1] / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")

start_marker = '    << ",\\"button_system_pin\\":" << buttonSystemPin\n'
if start_marker not in t:
    print("nothing to revert")
    raise SystemExit(0)

start = t.index(start_marker)
end_marker = '    << "\\",\\"button_flags\\":" << readButtonFlags()\n'
end = t.index(end_marker) + len(end_marker)
t = t[:start] + t[end:]
p.write_text(t, encoding="utf-8")
print("reverted heartbeat insertion")
