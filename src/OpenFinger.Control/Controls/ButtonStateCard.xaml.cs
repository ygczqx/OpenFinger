namespace OpenFinger.Control.Controls;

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
