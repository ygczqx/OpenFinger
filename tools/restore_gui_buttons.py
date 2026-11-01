"""Restore the GUI physical-button cards + the packet-field plumbing (side-keyed version)."""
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
    print("patched:", label)


# ---------- controls ----------
CARD_XAML.write_text("""<UserControl x:Class="OpenFinger.Control.Controls.ButtonStateCard"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
             xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
             mc:Ignorable="d">
    <Border x:Name="RootBorder" Style="{StaticResource CardBorderStyle}" Padding="12,9">
        <DockPanel LastChildFill="True">
            <Ellipse x:Name="StateDot"
                     Width="10"
                     Height="10"
                     Fill="{DynamicResource BrushTrack}"
                     DockPanel.Dock="Right"
                     VerticalAlignment="Center" />
            <TextBlock x:Name="LabelText"
                       Text="{Binding ButtonLabel, RelativeSource={RelativeSource AncestorType=UserControl}}"
                       FontSize="13"
                       FontWeight="Medium"
                       Foreground="{DynamicResource BrushSubText}"
                       VerticalAlignment="Center" />
        </DockPanel>
    </Border>
</UserControl>
""", encoding="utf-8")

CARD_CS.write_text("""namespace OpenFinger.Control.Controls;

/// <summary>
/// 物理按键的实时状态卡片：按下时圆点与文字高亮，松开恢复灰色。
/// </summary>
public partial class ButtonStateCard : UserControl
{
    public static readonly DependencyProperty ButtonLabelProperty = DependencyProperty.Register(
        nameof(ButtonLabel), typeof(string), typeof(ButtonStateCard), new PropertyMetadata(string.Empty));

    public ButtonStateCard()
    {
        InitializeComponent();
    }

    public string ButtonLabel
    {
        get => (string)GetValue(ButtonLabelProperty);
        set => SetValue(ButtonLabelProperty, value);
    }

    public void SetActive(bool active)
    {
        var brush = (active
            ? TryFindResource("BrushPrimary")
            : TryFindResource("BrushTrack")) as Brush ?? Brushes.Gray;
        StateDot.Fill = brush;

        var textBrush = (active
            ? TryFindResource("BrushText")
            : TryFindResource("BrushSubText")) as Brush ?? Brushes.Gray;
        LabelText.Foreground = textBrush;
        LabelText.FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium;
    }
}
""", encoding="utf-8")
print("recreated: ButtonStateCard")

# ---------- packet parse ----------
edit(DISC,
     "    public event Action<string, int[], int, bool?, int?, int?, bool?>? PacketReceived;\n",
     "    // 最后一个参数是物理按键位：bit0=系统键, bit1=A(左手 X), bit2=B(左手 Y)。\n"
     "    public event Action<string, int[], int, bool?, int?, int?, bool?, int>? PacketReceived;\n",
     "event")

edit(DISC,
     "    private static bool TryParseAdcPacket(string text, out int[] raws, out int mask, out bool? trackingEnabled, out int? joystickRawX, out int? joystickRawY, out bool? joystickPressed)\n",
     "    private static bool TryParseAdcPacket(string text, out int[] raws, out int mask, out bool? trackingEnabled, out int? joystickRawX, out int? joystickRawY, out bool? joystickPressed, out int buttonFlags)\n",
     "parse-signature")

edit(DISC,
     "        joystickPressed = null;\n",
     "        joystickPressed = null;\n        buttonFlags = 0;\n",
     "parse-init")

edit(DISC,
     "        if (parts.Length > 12)\n        {\n            joystickPressed = ParseBool(parts[12]);\n",
     "        if (parts.Length > 13)\n        {\n            buttonFlags = ParseInt(parts, 13, 0);\n        }\n\n"
     "        if (parts.Length > 12)\n        {\n            joystickPressed = ParseBool(parts[12]);\n",
     "parse-field")

edit(DISC,
     "            if (TryParseAdcPacket(text, out var raws, out var mask, out var trackingEnabled, out var joystickRawX, out var joystickRawY, out var joystickPressed))\n"
     "            {\n"
     "                PacketReceived?.Invoke(sourceIp, raws, mask, trackingEnabled, joystickRawX, joystickRawY, joystickPressed);\n",
     "            if (TryParseAdcPacket(text, out var raws, out var mask, out var trackingEnabled, out var joystickRawX, out var joystickRawY, out var joystickPressed, out var buttonFlags))\n"
     "            {\n"
     "                PacketReceived?.Invoke(sourceIp, raws, mask, trackingEnabled, joystickRawX, joystickRawY, joystickPressed, buttonFlags);\n",
     "event-invoke")

# ---------- backend ----------
edit(BACK,
     "    private void OnPacketReceived(string sourceIp, int[] raws, int mask, bool? trackingEnabled, int? joystickRawX, int? joystickRawY, bool? joystickPressed)\n"
     "    {\n"
     "        var nowUtc = DateTime.UtcNow;\n"
     "        var side = ResolveSideForSourceIp(sourceIp);\n",
     "    // 每只手最近一次上报的物理按键位（bit0=系统, bit1=A/X, bit2=B/Y）。按手存，不依赖设备 IP。\n"
     "    private readonly ConcurrentDictionary<string, int> _physicalButtonFlags = new();\n"
     "\n"
     "    private int GetPhysicalButtonFlags(string side)\n"
     "    {\n"
     "        return _physicalButtonFlags.TryGetValue(side, out var flags) ? flags : 0;\n"
     "    }\n"
     "\n"
     "    private void OnPacketReceived(string sourceIp, int[] raws, int mask, bool? trackingEnabled, int? joystickRawX, int? joystickRawY, bool? joystickPressed, int buttonFlags)\n"
     "    {\n"
     "        var nowUtc = DateTime.UtcNow;\n"
     "        var side = ResolveSideForSourceIp(sourceIp);\n"
     "        _physicalButtonFlags[side] = buttonFlags;\n",
     "handler")

edit(BACK,
     '        _runtimePublisher?.UpdateVirtualButtons("left", leftGestureButtons.TriggerClick, leftGestureButtons.GripClick, leftGestureButtons.PrimaryClick, leftGestureButtons.SecondaryClick, leftGestureButtons.SystemClick);\n'
     '        _runtimePublisher?.UpdateVirtualButtons("right", rightGestureButtons.TriggerClick, rightGestureButtons.GripClick, rightGestureButtons.PrimaryClick, rightGestureButtons.SecondaryClick, rightGestureButtons.SystemClick);\n',
     "        // 物理按键与手势按键取或：任意一路按下都算按下。\n"
     '        var leftPhysicalButtons = GetPhysicalButtonFlags("left");\n'
     '        var rightPhysicalButtons = GetPhysicalButtonFlags("right");\n'
     "        _runtimePublisher?.UpdateVirtualButtons(\n"
     '            "left",\n'
     "            leftGestureButtons.TriggerClick,\n"
     "            leftGestureButtons.GripClick,\n"
     "            leftGestureButtons.PrimaryClick || (leftPhysicalButtons & 2) != 0,\n"
     "            leftGestureButtons.SecondaryClick || (leftPhysicalButtons & 4) != 0,\n"
     "            leftGestureButtons.SystemClick || (leftPhysicalButtons & 1) != 0);\n"
     "        _runtimePublisher?.UpdateVirtualButtons(\n"
     '            "right",\n'
     "            rightGestureButtons.TriggerClick,\n"
     "            rightGestureButtons.GripClick,\n"
     "            rightGestureButtons.PrimaryClick || (rightPhysicalButtons & 2) != 0,\n"
     "            rightGestureButtons.SecondaryClick || (rightPhysicalButtons & 4) != 0,\n"
     "            rightGestureButtons.SystemClick || (rightPhysicalButtons & 1) != 0);\n",
     "or-buttons")

edit(BACK,
     "        StatusPageView.SetHandRoleMode(ClaimHandRole);\n",
     "        StatusPageView.SetHandRoleMode(ClaimHandRole);\n"
     "        // 校准页的物理按键实时指示（直接反映设备上报）。\n"
     "        CalibrationPageView.UpdateButtonStates(\n"
     '            GetPhysicalButtonFlags("left"),\n'
     '            GetPhysicalButtonFlags("right"));\n',
     "refresh-call")

# ---------- calibration page ----------
edit(PAGE,
     '                                    <controls:FingerCard x:Name="FingerLPinky" Margin="0,0,0,10" />\n',
     '                                    <controls:FingerCard x:Name="FingerLPinky" Margin="0,0,0,10" />\n'
     "\n"
     '                                    <controls:ButtonStateCard x:Name="ButtonLeftX" ButtonLabel="X 按键" Margin="0,0,0,6" />\n'
     '                                    <controls:ButtonStateCard x:Name="ButtonLeftY" ButtonLabel="Y 按键" Margin="0,0,0,6" />\n'
     '                                    <controls:ButtonStateCard x:Name="ButtonLeftSystem" ButtonLabel="系统键" Margin="0,0,0,10" />\n',
     "left-cards")

edit(PAGE,
     '                                    <controls:FingerCard x:Name="FingerRPinky" Margin="0,0,0,10" />\n',
     '                                    <controls:FingerCard x:Name="FingerRPinky" Margin="0,0,0,10" />\n'
     "\n"
     '                                    <controls:ButtonStateCard x:Name="ButtonRightA" ButtonLabel="A 按键" Margin="0,0,0,6" />\n'
     '                                    <controls:ButtonStateCard x:Name="ButtonRightB" ButtonLabel="B 按键" Margin="0,0,0,6" />\n'
     '                                    <controls:ButtonStateCard x:Name="ButtonRightSystem" ButtonLabel="系统键" Margin="0,0,0,10" />\n',
     "right-cards")

edit(PAGE_CS,
     "    public void SetAdvancedMode(bool enabled)\n",
     "    /// <summary>\n"
     "    /// 物理按键实时指示：bit0=系统键, bit1=A/X, bit2=B/Y。\n"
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
     "\n"
     "    public void SetAdvancedMode(bool enabled)\n",
     "page-api")

print("done")
