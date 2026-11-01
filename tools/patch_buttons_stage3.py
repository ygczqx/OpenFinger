"""Stage 3: carry the three physical button bits from the OFADC packet into the virtual buttons."""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CTL = ROOT / "src" / "OpenFinger.Control"
DISCOVERY = CTL / "Core" / "DiscoveryRuntime.cs"
BACKEND = CTL / "MainWindow.Backend.cs"


def patch(path: Path, anchor: str, replacement: str, label: str) -> None:
    text = path.read_text(encoding="utf-8")
    n = text.count(anchor)
    if n != 1:
        raise SystemExit(f"[{label}] anchor count={n} (want 1)")
    path.write_text(text.replace(anchor, replacement, 1), encoding="utf-8")
    print("patched:", label)


# 1) event carries the button bitmask
patch(
    DISCOVERY,
    "    public event Action<string, int[], int, bool?, int?, int?, bool?>? PacketReceived;\n",
    "    // 最后一个参数是物理按键位：bit0=系统键, bit1=A(左手 X), bit2=B(左手 Y)。\n"
    "    public event Action<string, int[], int, bool?, int?, int?, bool?, int>? PacketReceived;\n",
    "event",
)

# 2) parse the 13th trailing field (old firmware simply omits it -> 0)
patch(
    DISCOVERY,
    "    private static bool TryParseAdcPacket(string text, out int[] raws, out int mask, out bool? trackingEnabled, out int? joystickRawX, out int? joystickRawY, out bool? joystickPressed)\n"
    "    {\n"
    "        raws = [-1, -1, -1, -1, -1];\n"
    "        mask = 0;\n"
    "        trackingEnabled = null;\n"
    "        joystickRawX = null;\n"
    "        joystickRawY = null;\n"
    "        joystickPressed = null;\n",
    "    private static bool TryParseAdcPacket(string text, out int[] raws, out int mask, out bool? trackingEnabled, out int? joystickRawX, out int? joystickRawY, out bool? joystickPressed, out int buttonFlags)\n"
    "    {\n"
    "        raws = [-1, -1, -1, -1, -1];\n"
    "        mask = 0;\n"
    "        trackingEnabled = null;\n"
    "        joystickRawX = null;\n"
    "        joystickRawY = null;\n"
    "        joystickPressed = null;\n"
    "        buttonFlags = 0;\n",
    "parse-signature",
)

# 3) read parts[13]
patch(
    DISCOVERY,
    "        if (parts.Length > 12)\n        {\n            joystickPressed = ParseBool(parts[12]);\n",
    "        if (parts.Length > 13)\n"
    "        {\n"
    "            buttonFlags = ParseInt(parts, 13, 0);\n"
    "        }\n"
    "\n"
    "        if (parts.Length > 12)\n        {\n            joystickPressed = ParseBool(parts[12]);\n",
    "parse-field",
)

# 4) forward it in the event
patch(
    DISCOVERY,
    "            if (TryParseAdcPacket(text, out var raws, out var mask, out var trackingEnabled, out var joystickRawX, out var joystickRawY, out var joystickPressed))\n"
    "            {\n"
    "                PacketReceived?.Invoke(sourceIp, raws, mask, trackingEnabled, joystickRawX, joystickRawY, joystickPressed);\n",
    "            if (TryParseAdcPacket(text, out var raws, out var mask, out var trackingEnabled, out var joystickRawX, out var joystickRawY, out var joystickPressed, out var buttonFlags))\n"
    "            {\n"
    "                PacketReceived?.Invoke(sourceIp, raws, mask, trackingEnabled, joystickRawX, joystickRawY, joystickPressed, buttonFlags);\n",
    "event-invoke",
)

# 5) handler stores the latest flags per hand
patch(
    BACKEND,
    "    private void OnPacketReceived(string sourceIp, int[] raws, int mask, bool? trackingEnabled, int? joystickRawX, int? joystickRawY, bool? joystickPressed)\n"
    "    {\n",
    "    private void OnPacketReceived(string sourceIp, int[] raws, int mask, bool? trackingEnabled, int? joystickRawX, int? joystickRawY, bool? joystickPressed, int buttonFlags)\n"
    "    {\n"
    "        _physicalButtonFlags[sourceIp] = buttonFlags;\n",
    "handler",
)

# 6) field for the per-device flags
patch(
    BACKEND,
    "    private void OnPacketReceived(string sourceIp, int[] raws, int mask, bool? trackingEnabled, int? joystickRawX, int? joystickRawY, bool? joystickPressed, int buttonFlags)\n",
    "    // 每台设备最近一次上报的物理按键位（bit0=系统, bit1=A/X, bit2=B/Y）。\n"
    "    private readonly ConcurrentDictionary<string, int> _physicalButtonFlags = new();\n"
    "\n"
    "    // 取某只手所属设备最近上报的按键位；没有设备就用 0。\n"
    "    private int GetPhysicalButtonFlags(string side)\n"
    "    {\n"
    "        var device = ResolveDeviceForSide(side);\n"
    "        if (device is null)\n"
    "        {\n"
    "            return 0;\n"
    "        }\n"
    "\n"
    "        return _physicalButtonFlags.TryGetValue(device.HostIp ?? string.Empty, out var flags) ? flags : 0;\n"
    "    }\n"
    "\n"
    "    private void OnPacketReceived(string sourceIp, int[] raws, int mask, bool? trackingEnabled, int? joystickRawX, int? joystickRawY, bool? joystickPressed, int buttonFlags)\n",
    "handler-field",
)

# 7) OR the physical bits into the virtual buttons sent to the driver
patch(
    BACKEND,
    '        _runtimePublisher?.UpdateVirtualButtons("left", leftGestureButtons.TriggerClick, leftGestureButtons.GripClick, leftGestureButtons.PrimaryClick, leftGestureButtons.SecondaryClick, leftGestureButtons.SystemClick);\n'
    '        _runtimePublisher?.UpdateVirtualButtons("right", rightGestureButtons.TriggerClick, rightGestureButtons.GripClick, rightGestureButtons.PrimaryClick, rightGestureButtons.SecondaryClick, rightGestureButtons.SystemClick);\n',
    "        // 物理按键与手势按键取或：任意一路按下都算按下。\n"
    "        var leftPhysicalButtons = GetPhysicalButtonFlags(\"left\");\n"
    "        var rightPhysicalButtons = GetPhysicalButtonFlags(\"right\");\n"
    '        _runtimePublisher?.UpdateVirtualButtons(\n'
    '            "left",\n'
    "            leftGestureButtons.TriggerClick,\n"
    "            leftGestureButtons.GripClick,\n"
    "            leftGestureButtons.PrimaryClick || (leftPhysicalButtons & 2) != 0,\n"
    "            leftGestureButtons.SecondaryClick || (leftPhysicalButtons & 4) != 0,\n"
    "            leftGestureButtons.SystemClick || (leftPhysicalButtons & 1) != 0);\n"
    '        _runtimePublisher?.UpdateVirtualButtons(\n'
    '            "right",\n'
    "            rightGestureButtons.TriggerClick,\n"
    "            rightGestureButtons.GripClick,\n"
    "            rightGestureButtons.PrimaryClick || (rightPhysicalButtons & 2) != 0,\n"
    "            rightGestureButtons.SecondaryClick || (rightPhysicalButtons & 4) != 0,\n"
    "            rightGestureButtons.SystemClick || (rightPhysicalButtons & 1) != 0);\n",
    "or-buttons",
)

print("done")
