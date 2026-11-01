from pathlib import Path

xaml = Path("src/OpenFinger.Control/Pages/CalibrationPage.xaml")
t = xaml.read_text(encoding="utf-8")

def indicator(name, label, margin):
    return f'''                                    <StackPanel Margin="{margin}" VerticalAlignment="Top">
                                        <Ellipse x:Name="{name}" Width="12" Height="12" Fill="{{DynamicResource BrushTrack}}" Stroke="{{DynamicResource BrushBorder}}" StrokeThickness="1" HorizontalAlignment="Center" />
                                        <TextBlock Text="{label}" FontSize="9.5" Margin="0,3,0,0" HorizontalAlignment="Center" Foreground="{{DynamicResource BrushSubText}}" />
                                    </StackPanel>
'''

left_block = (
    indicator("CompactBtnLeftX", "X", "8,0,0,0")
    + indicator("CompactBtnLeftY", "Y", "6,0,0,0")
    + indicator("CompactBtnLeftSystem", "系统", "6,0,10,0")
)

right_block = (
    indicator("CompactBtnRightA", "A", "8,0,0,0")
    + indicator("CompactBtnRightB", "B", "6,0,0,0")
    + indicator("CompactBtnRightSystem", "系统", "6,0,10,0")
)

left_anchor = '''                                    <Grid Width="34" Height="34" Margin="0,0,34,0" VerticalAlignment="Top">'''
if t.count(left_anchor) != 1:
    raise SystemExit(f"left anchor count={t.count(left_anchor)}")
t = t.replace(left_anchor, left_block + left_anchor, 1)

right_anchor = '''                                    <Grid Width="34" Height="34" VerticalAlignment="Top">'''
if t.count(right_anchor) != 1:
    raise SystemExit(f"right anchor count={t.count(right_anchor)}")
t = t.replace(right_anchor, right_block + right_anchor, 1)

xaml.write_text(t, encoding="utf-8")
print("patched: compact panel button indicators")

cs = Path("src/OpenFinger.Control/Pages/CalibrationPage.xaml.cs")
t = cs.read_text(encoding="utf-8")
old = '''        ButtonRightA.SetActive((rightFlags & 2) != 0);
        ButtonRightB.SetActive((rightFlags & 4) != 0);
        ButtonRightSystem.SetActive((rightFlags & 1) != 0);
    }
'''
new = '''        ButtonRightA.SetActive((rightFlags & 2) != 0);
        ButtonRightB.SetActive((rightFlags & 4) != 0);
        ButtonRightSystem.SetActive((rightFlags & 1) != 0);

        // 紧凑概览里的三个小圆点
        SetCompactButtonDot(CompactBtnLeftX, (leftFlags & 2) != 0);
        SetCompactButtonDot(CompactBtnLeftY, (leftFlags & 4) != 0);
        SetCompactButtonDot(CompactBtnLeftSystem, (leftFlags & 1) != 0);
        SetCompactButtonDot(CompactBtnRightA, (rightFlags & 2) != 0);
        SetCompactButtonDot(CompactBtnRightB, (rightFlags & 4) != 0);
        SetCompactButtonDot(CompactBtnRightSystem, (rightFlags & 1) != 0);
    }

    private void SetCompactButtonDot(Ellipse? dot, bool active)
    {
        if (dot is null)
        {
            return;
        }

        dot.Fill = (active
            ? TryFindResource("BrushPrimary")
            : TryFindResource("BrushTrack")) as Brush ?? Brushes.Gray;
    }
'''
if t.count(old) != 1:
    raise SystemExit(f"cs anchor count={t.count(old)}")
cs.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: UpdateButtonStates handles compact dots")
