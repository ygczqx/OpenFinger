"""Add live physical-button indicators (X/Y/system on the left, A/B/system on the right)
to the calibration page, between the pinky finger card and the joystick block."""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CTL = ROOT / "src" / "OpenFinger.Control"

CARD_XAML = CTL / "Controls" / "ButtonStateCard.xaml"
CARD_CS = CTL / "Controls" / "ButtonStateCard.xaml.cs"
PAGE_XAML = CTL / "Pages" / "CalibrationPage.xaml"
PAGE_CS = CTL / "Pages" / "CalibrationPage.xaml.cs"
BACKEND = CTL / "MainWindow.Backend.cs"

CARD_XAML.write_text(
    """<UserControl x:Class="OpenFinger.Control.Controls.ButtonStateCard"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
             xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
             mc:Ignorable="d">
    <Border x:Name="RootBorder"
            Style="{StaticResource CardBorderStyle}"
            Padding="12,9">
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
""",
    encoding="utf-8",
)

CARD_CS.write_text(
    """namespace OpenFinger.Control.Controls;

/// <summary>
/// 一个物理按键的实时状态卡片：按下时圆点与文字变高亮色，松开恢复灰色。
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
        var brush = active
            ? TryFindResource("BrushPrimary") ?? Brushes.LimeGreen
            : TryFindResource("BrushTrack") ?? Brushes.Gray;
        StateDot.Fill = brush;

        var textBrush = active
            ? TryFindResource("BrushText") ?? Brushes.White
            : TryFindResource("BrushSubText") ?? Brushes.Gray;
        LabelText.Foreground = textBrush;
        LabelText.FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium;
    }
}
""",
    encoding="utf-8",
)


def patch(path: Path, anchor: str, replacement: str, label: str) -> None:
    text = path.read_text(encoding="utf-8")
    n = text.count(anchor)
    if n != 1:
        raise SystemExit(f"[{label}] anchor count={n} (want 1)")
    path.write_text(text.replace(anchor, replacement, 1), encoding="utf-8")
    print("patched:", label)


# insert the six cards after each pinky card
patch(
    PAGE_XAML,
    '                                    <controls:FingerCard x:Name="FingerLPinky" Margin="0,0,0,10" />\n',
    '                                    <controls:FingerCard x:Name="FingerLPinky" Margin="0,0,0,10" />\n'
    "\n"
    '                                    <controls:ButtonStateCard x:Name="ButtonLeftX" ButtonLabel="X 按键" Margin="0,0,0,6" />\n'
    '                                    <controls:ButtonStateCard x:Name="ButtonLeftY" ButtonLabel="Y 按键" Margin="0,0,0,6" />\n'
    '                                    <controls:ButtonStateCard x:Name="ButtonLeftSystem" ButtonLabel="系统键" Margin="0,0,0,10" />\n',
    "left-cards",
)

patch(
    PAGE_XAML,
    '                                    <controls:FingerCard x:Name="FingerRPinky" Margin="0,0,0,10" />\n',
    '                                    <controls:FingerCard x:Name="FingerRPinky" Margin="0,0,0,10" />\n'
    "\n"
    '                                    <controls:ButtonStateCard x:Name="ButtonRightA" ButtonLabel="A 按键" Margin="0,0,0,6" />\n'
    '                                    <controls:ButtonStateCard x:Name="ButtonRightB" ButtonLabel="B 按键" Margin="0,0,0,6" />\n'
    '                                    <controls:ButtonStateCard x:Name="ButtonRightSystem" ButtonLabel="系统键" Margin="0,0,0,10" />\n',
    "right-cards",
)

# page API
patch(
    PAGE_CS,
    "    public void SetAdvancedMode(bool enabled)\n",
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
    "\n"
    "    public void SetAdvancedMode(bool enabled)\n",
    "page-api",
)

# feed it from the regular UI refresh
patch(
    BACKEND,
    "        StatusPageView.SetHandRoleMode(ClaimHandRole);\n",
    "        StatusPageView.SetHandRoleMode(ClaimHandRole);\n"
    "        // 校准页的物理按键实时指示（不经过手势映射，直接反映设备上报）。\n"
    "        CalibrationPageView.UpdateButtonStates(\n"
    "            GetPhysicalButtonFlags(\"left\"),\n"
    "            GetPhysicalButtonFlags(\"right\"));\n",
    "backend-call",
)

print("done")
