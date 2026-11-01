from pathlib import Path
X = Path("src/OpenFinger.Control/Pages/FirmwarePage.xaml")
CS = Path("src/OpenFinger.Control/Pages/FirmwarePage.xaml.cs")

t = X.read_text(encoding="utf-8")

def rep(old, new, label, text=None):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 删除"刷写内容"卡片里的 BootHint 卡片
rep('''                    <Border Background="{DynamicResource BrushWarningBg}" BorderBrush="{DynamicResource BrushWarningBorder}" BorderThickness="1" CornerRadius="8" Padding="12,10" Margin="0,12,0,0">
                        <TextBlock x:Name="BootHintTextBlock"
                                   Text="刷写前请确认设备可进入下载模式。"
                                   Foreground="{DynamicResource BrushWarningText}"
                                   TextWrapping="Wrap" />
                    </Border>
''', "", "删除刷写内容里的 BootHint 卡片")

# 2) 开始刷写 -> 电位器刷写
rep('Content="开始刷写" Click="OnStartFlashClick"', 'Content="电位器刷写" Click="OnStartFlashClick"', "按钮改名")

X.write_text(t, encoding="utf-8")

# 3) 代码里去掉 BootHintTextBlock 赋值
c = CS.read_text(encoding="utf-8")
old = '''        BootHintTextBlock.Text = string.IsNullOrWhiteSpace(state.BootHint)
            ? "刷写前请确认设备可进入下载模式。"
            : state.BootHint;
'''
if c.count(old) != 1:
    raise SystemExit("cs boothint count=" + str(c.count(old)))
c = c.replace(old, "", 1)
CS.write_text(c, encoding="utf-8")
print("patched: 去掉 BootHintTextBlock 赋值")
