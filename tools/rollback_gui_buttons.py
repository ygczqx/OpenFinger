"""Roll the GUI side back: remove the live physical-button cards, the packet-field parse,
and the OR into the virtual buttons. The flash dialog's pin selectors stay (they belong to
the firmware feature, which is kept)."""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CTL = ROOT / "src" / "OpenFinger.Control"
DISC = CTL / "Core" / "DiscoveryRuntime.cs"
BACK = CTL / "MainWindow.Backend.cs"
PAGE = CTL / "Pages" / "CalibrationPage.xaml"
PAGE_CS = CTL / "Pages" / "CalibrationPage.xaml.cs"
CARD_XAML = CTL / "Controls" / "ButtonStateCard.xaml"
CARD_CS = CTL / "Controls" / "ButtonStateCard.xaml.cs"


def edit(path: Path, old: str, new: str, label: str) -> None:
    t = path.read_text(encoding="utf-8")
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    path.write_text(t.replace(old, new, 1), encoding="utf-8")
    print("reverted:", label)


# --- DiscoveryRuntime ---
edit(DISC,
     "    // 最后一个参数是物理按键位：bit0=系统键, bit1=A(左手 X), bit2=B(左手 Y)。\n"
     "    public event Action<string, int[], int, bool?, int?, int?, bool?, int>? PacketReceived;\n",
     "    public event Action<string, int[], int, bool?, int?, int?, bool?>? PacketReceived;\n",
     "event")

edit(DISC,
     "    private static bool TryParseAdcPacket(string text, out int[] raws, out int mask, out bool? trackingEnabled, out int? joystickRawX, out int? joystickRawY, out bool? joystickPressed, out int buttonFlags)\n",
     "    private static bool TryParseAdcPacket(string text, out int[] raws, out int mask, out bool? trackingEnabled, out int? joystickRawX, out int? joystickRawY, out bool? joystickPressed)\n",
     "parse-signature")

edit(DISC,
     "        joystickPressed = null;\n        buttonFlags = 0;\n",
     "        joystickPressed = null;\n",
     "parse-init")

edit(DISC,
     "        if (parts.Length > 13)\n        {\n            buttonFlags = ParseInt(parts, 13, 0);\n        }\n\n",
     "",
     "parse-field")

edit(DISC,
     "            if (TryParseAdcPacket(text, out var raws, out var mask, out var trackingEnabled, out var joystickRawX, out var joystickRawY, out var joystickPressed, out var buttonFlags))\n"
     "            {\n"
     "                PacketReceived?.Invoke(sourceIp, raws, mask, trackingEnabled, joystickRawX, joystickRawY, joystickPressed, buttonFlags);\n",
     "            if (TryParseAdcPacket(text, out var raws, out var mask, out var trackingEnabled, out var joystickRawX, out var joystickRawY, out var joystickPressed))\n"
     "            {\n"
     "                PacketReceived?.Invoke(sourceIp, raws, mask, trackingEnabled, joystickRawX, joystickRawY, joystickPressed);\n",
     "event-invoke")

# --- MainWindow.Backend ---
edit(BACK,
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
     "        return _physicalButtonFlags.TryGetValue(side, out var flags) ? flags : 0;\n"
     "    }\n"
     "\n"
     "    private void OnPacketReceived(string sourceIp, int[] raws, int mask, bool? trackingEnabled, int? joystickRawX, int? joystickRawY, bool? joystickPressed, int buttonFlags)\n"
     "    {\n"
     "        var nowUtc = DateTime.UtcNow;\n"
     "        var side = ResolveSideForSourceIp(sourceIp);\n"
     "        // 按左右手存，避免依赖设备 IP 字段是否就绪。\n"
     "        _physicalButtonFlags[side] = buttonFlags;\n",
     "    private void OnPacketReceived(string sourceIp, int[] raws, int mask, bool? trackingEnabled, int? joystickRawX, int? joystickRawY, bool? joystickPressed)\n"
     "    {\n"
     "        var nowUtc = DateTime.UtcNow;\n"
     "        var side = ResolveSideForSourceIp(sourceIp);\n",
     "handler+field")

edit(BACK,
     "        // 物理按键与手势按键取或：任意一路按下都算按下。\n"
     "        var leftPhysicalButtons = GetPhysicalButtonFlags(\"left\");\n"
     "        var rightPhysicalButtons = GetPhysicalButtonFlags(\"right\");\n"
     "        _runtimePublisher?.UpdateVirtualButtons(\n"
     "            \"left\",\n"
     "            leftGestureButtons.TriggerClick,\n"
     "            leftGestureButtons.GripClick,\n"
     "            leftGestureButtons.PrimaryClick || (leftPhysicalButtons & 2) != 0,\n"
     "            leftGestureButtons.SecondaryClick || (leftPhysicalButtons & 4) != 0,\n"
     "            leftGestureButtons.SystemClick || (leftPhysicalButtons & 1) != 0);\n"
     "        _runtimePublisher?.UpdateVirtualButtons(\n"
     "            \"right\",\n"
     "            rightGestureButtons.TriggerClick,\n"
     "            rightGestureButtons.GripClick,\n"
     "            rightGestureButtons.PrimaryClick || (rightPhysicalButtons & 2) != 0,\n"
     "            rightGestureButtons.SecondaryClick || (rightPhysicalButtons & 4) != 0,\n"
     "            rightGestureButtons.SystemClick || (rightPhysicalButtons & 1) != 0);\n",
     "        _runtimePublisher?.UpdateVirtualButtons(\"left\", leftGestureButtons.TriggerClick, leftGestureButtons.GripClick, leftGestureButtons.PrimaryClick, leftGestureButtons.SecondaryClick, leftGestureButtons.SystemClick);\n"
     "        _runtimePublisher?.UpdateVirtualButtons(\"right\", rightGestureButtons.TriggerClick, rightGestureButtons.GripClick, rightGestureButtons.PrimaryClick, rightGestureButtons.SecondaryClick, rightGestureButtons.SystemClick);\n",
     "or-buttons")

edit(BACK,
     "        // 校准页的物理按键实时指示（不经过手势映射，直接反映设备上报）。\n"
     "        CalibrationPageView.UpdateButtonStates(\n"
     "            GetPhysicalButtonFlags(\"left\"),\n"
     "            GetPhysicalButtonFlags(\"right\"));\n",
     "",
     "refresh-call")

# --- CalibrationPage XAML: remove the six cards ---
xaml = PAGE.read_text(encoding="utf-8")
for name in ("ButtonLeftX", "ButtonLeftY", "ButtonLeftSystem", "ButtonRightA", "ButtonRightB", "ButtonRightSystem"):
    lines = [ln for ln in xaml.splitlines(keepends=True) if f'x:Name="{name}"' not in ln]
    xaml = "".join(lines)
PAGE.write_text(xaml, encoding="utf-8")
print("reverted: cards-xaml")

# --- CalibrationPage code-behind: remove UpdateButtonStates ---
edit(PAGE_CS,
     "    /// <summary>\n"
     "    /// 更新三个物理按键的实时指示：bit0=系统键, bit1=A/X, bit2=B/Y。\n"
     "    /// </summary>\n"
     "    public void UpdateButtonStates(int leftFlags, int rightFlags)\n"
     "    {\n"
     "        ButtonLeftX.SetActive((leftFlags & 2) != 0);\n"
     "        ButtonLeftY.SetActive((leftFlags & 4) != 0);\n"
     "        ButtonLeftSystem.SetActive((leftFlags & 1) != 0);\n"
     "        ButtonRightA.SetActive((rightFlags & 2) != 0);\n"
     "        ButtonRightB.SetActive((rightFlags & 4) != 0);\n"
     "        ButtonRightSystem.SetActive((rightFlags & 1) != 0);\n"
     "    }\n"
     "\n",
     "",
     "page-api")

for f in (CARD_XAML, CARD_CS):
    if f.exists():
        f.unlink()
        print("deleted:", f.name)
print("done")
