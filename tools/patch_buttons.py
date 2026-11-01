"""Stage 1: add three optional button pins (system / A / B) to the shared firmware.

Every replacement asserts that the anchor exists exactly once, so a partial or
already-applied patch fails loudly instead of silently producing a broken build.
"""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
INO = ROOT / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
HEADER = ROOT / "src" / "firmware" / "esp32s3" / "include" / "openfinger_pin_config.h"
MANIFEST = (
    ROOT / "src" / "OpenFinger.Control" / "FirmwarePackages" / "esp32s3-supermini-0.2.0" / "manifest.json"
)


def patch(text: str, anchor: str, addition: str, label: str) -> str:
    count = text.count(anchor)
    if count != 1:
        raise SystemExit(f"[{label}] anchor found {count} times (expected 1): {anchor[:60]!r}")
    return text.replace(anchor, addition, 1)


ino = INO.read_text(encoding="utf-8")

# 1) compile-time fallbacks
ino = patch(
    ino,
    "#define OPENFINGER_BATTERY_FULL_VOLTAGE 4.20f\n",
    "#define OPENFINGER_BATTERY_FULL_VOLTAGE 4.20f\n"
    "\n"
    "#ifndef OPENFINGER_BUTTON_SYSTEM_PIN\n"
    "#define OPENFINGER_BUTTON_SYSTEM_PIN -1\n"
    "#endif\n"
    "\n"
    "#ifndef OPENFINGER_BUTTON_A_PIN\n"
    "#define OPENFINGER_BUTTON_A_PIN -1\n"
    "#endif\n"
    "\n"
    "#ifndef OPENFINGER_BUTTON_B_PIN\n"
    "#define OPENFINGER_BUTTON_B_PIN -1\n"
    "#endif\n",
    "fallbacks",
)

# 2) compile-time defaults
ino = patch(
    ino,
    "static const int DEFAULT_BATTERY_CHARGE_PIN = OPENFINGER_BATTERY_CHARGE_PIN;\n",
    "static const int DEFAULT_BATTERY_CHARGE_PIN = OPENFINGER_BATTERY_CHARGE_PIN;\n"
    "static const int DEFAULT_BUTTON_SYSTEM_PIN = OPENFINGER_BUTTON_SYSTEM_PIN;\n"
    "static const int DEFAULT_BUTTON_A_PIN = OPENFINGER_BUTTON_A_PIN;\n"
    "static const int DEFAULT_BUTTON_B_PIN = OPENFINGER_BUTTON_B_PIN;\n",
    "defaults",
)

# 3) runtime pin variables + button helpers
ino = patch(
    ino,
    "int batteryChargePin = OPENFINGER_BATTERY_CHARGE_PIN;\n",
    "int batteryChargePin = OPENFINGER_BATTERY_CHARGE_PIN;\n"
    "int buttonSystemPin = OPENFINGER_BUTTON_SYSTEM_PIN;\n"
    "int buttonAPin = OPENFINGER_BUTTON_A_PIN;\n"
    "int buttonBPin = OPENFINGER_BUTTON_B_PIN;\n"
    "\n"
    "// 三个独立按键共用 INPUT_PULLUP（按键另一端接 GND，低电平=按下）。\n"
    "// 引脚为 -1 表示\"不使用按键\"，完全不接入、不读、上报为 0。\n"
    "static void buttonInitIfNeeded() {\n"
    "  static int lastSystem = -2;\n"
    "  static int lastA = -2;\n"
    "  static int lastB = -2;\n"
    "  if (lastSystem == buttonSystemPin && lastA == buttonAPin && lastB == buttonBPin) {\n"
    "    return;\n"
    "  }\n"
    "  lastSystem = buttonSystemPin;\n"
    "  lastA = buttonAPin;\n"
    "  lastB = buttonBPin;\n"
    "  const int pins[3] = { buttonSystemPin, buttonAPin, buttonBPin };\n"
    "  for (int i = 0; i < 3; i++) {\n"
    "    if (pins[i] >= 0) {\n"
    "      pinMode(pins[i], INPUT_PULLUP);\n"
    "    }\n"
    "  }\n"
    "}\n"
    "\n"
    "// bit0 = 系统键, bit1 = A(左手 X), bit2 = B(左手 Y)\n"
    "static int readButtonFlags() {\n"
    "  buttonInitIfNeeded();\n"
    "  int flags = 0;\n"
    "  if (buttonSystemPin >= 0 && digitalRead(buttonSystemPin) == LOW) flags |= 1;\n"
    "  if (buttonAPin >= 0 && digitalRead(buttonAPin) == LOW) flags |= 2;\n"
    "  if (buttonBPin >= 0 && digitalRead(buttonBPin) == LOW) flags |= 4;\n"
    "  return flags;\n"
    "}\n",
    "runtime-vars",
)

# 4) persist
ino = patch(
    ino,
    '  prefs.putInt("battery_charge", batteryChargePin);\n',
    '  prefs.putInt("battery_charge", batteryChargePin);\n'
    '  prefs.putInt("button_system", buttonSystemPin);\n'
    '  prefs.putInt("button_a", buttonAPin);\n'
    '  prefs.putInt("button_b", buttonBPin);\n',
    "save",
)

# 5) restore
ino = patch(
    ino,
    '  batteryChargePin = prefs.getInt("battery_charge", DEFAULT_BATTERY_CHARGE_PIN);\n',
    '  batteryChargePin = prefs.getInt("battery_charge", DEFAULT_BATTERY_CHARGE_PIN);\n'
    '  buttonSystemPin = prefs.getInt("button_system", DEFAULT_BUTTON_SYSTEM_PIN);\n'
    '  buttonAPin = prefs.getInt("button_a", DEFAULT_BUTTON_A_PIN);\n'
    '  buttonBPin = prefs.getInt("button_b", DEFAULT_BUTTON_B_PIN);\n',
    "load",
)

# 6) serial config keys
ino = patch(
    ino,
    '  String batteryChargeText = getParam(query, "battery_charge_pin");\n',
    '  String batteryChargeText = getParam(query, "battery_charge_pin");\n'
    '  String buttonSystemText = getParam(query, "button_system_pin");\n'
    '  String buttonAText = getParam(query, "button_a_pin");\n'
    '  String buttonBText = getParam(query, "button_b_pin");\n',
    "config-keys",
)
ino = patch(
    ino,
    "  if (batteryChargeText.length() > 0) batteryChargePin = batteryChargeText.toInt();\n",
    "  if (batteryChargeText.length() > 0) batteryChargePin = batteryChargeText.toInt();\n"
    "  if (buttonSystemText.length() > 0) buttonSystemPin = buttonSystemText.toInt();\n"
    "  if (buttonAText.length() > 0) buttonAPin = buttonAText.toInt();\n"
    "  if (buttonBText.length() > 0) buttonBPin = buttonBText.toInt();\n"
    "  buttonInitIfNeeded();\n",
    "config-assign",
)

# 7) report: one extra field at the end (old parsers ignore trailing fields)
ino = patch(
    ino,
    '    "OFADC,%lu,%lu,%u,%d,%d,%d,%d,%d,%d,%d,%d,%d\\n",\n',
    '    "OFADC,%lu,%lu,%u,%d,%d,%d,%d,%d,%d,%d,%d,%d,%d\\n",\n',
    "report-format",
)
ino = patch(
    ino,
    "    joystickRawX,\n    joystickRawY,\n    joystickSwFlag\n  );\n",
    "    joystickRawX,\n    joystickRawY,\n    joystickSwFlag,\n    readButtonFlags()\n  );\n",
    "report-args",
)

INO.write_text(ino, encoding="utf-8")

# header defaults
header = HEADER.read_text(encoding="utf-8")
if "OPENFINGER_BUTTON_SYSTEM_PIN" not in header:
    header = header.replace(
        "#define OPENFINGER_JOYSTICK_SW_PIN -1\n",
        "#define OPENFINGER_JOYSTICK_SW_PIN -1\n"
        "#define OPENFINGER_BUTTON_SYSTEM_PIN -1\n"
        "#define OPENFINGER_BUTTON_A_PIN -1\n"
        "#define OPENFINGER_BUTTON_B_PIN -1\n",
        1,
    )
    HEADER.write_text(header, encoding="utf-8")

# package default profile
manifest = MANIFEST.read_text(encoding="utf-8")
if '"button_system_pin"' not in manifest:
    manifest = manifest.replace(
        '    "joystick_sw_pin": -1\n',
        '    "joystick_sw_pin": -1,\n'
        '    "button_system_pin": -1,\n'
        '    "button_a_pin": -1,\n'
        '    "button_b_pin": -1\n',
        1,
    )
    MANIFEST.write_text(manifest, encoding="utf-8")

print("patched:", INO.name, HEADER.name, MANIFEST.name)
