"""Roll the firmware back to the ~09:53 state: keep the three-button support,
remove the later debug additions (BTNDBG serial print + statusJson button fields)."""
from pathlib import Path

p = Path(__file__).resolve().parents[1] / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")

removed = []

# 1) BTNDBG serial debug block
start_marker = "  // 调试：每秒打印一次三个按键引脚的实际状态"
if start_marker in t:
    start = t.index(start_marker)
    end_marker = "      readButtonFlags());\n  }\n\n"
    end = t.index(end_marker, start) + len(end_marker)
    t = t[:start] + t[end:]
    removed.append("BTNDBG serial print")

# 2) statusJson button debug fields
start_marker = '  json += ",\\"button_system_pin\\":" + String(buttonSystemPin);\n'
if start_marker in t:
    start = t.index(start_marker)
    end_marker = '  json += ",\\"button_flags\\":" + String(readButtonFlags());\n'
    end = t.index(end_marker, start) + len(end_marker)
    t = t[:start] + t[end:]
    removed.append("statusJson button fields")

p.write_text(t, encoding="utf-8")
print("removed:", removed if removed else "nothing (already at target state)")
