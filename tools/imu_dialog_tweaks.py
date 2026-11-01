from pathlib import Path

X = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control" / "FirmwareSetupDialog.xaml"
CS = X.with_suffix(".xaml.cs")

t = X.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 手指输入表头：输入引脚 -> SCL，共享来源 -> SDA
rep('<TextBlock Grid.Row="0" Grid.Column="1" Text="输入引脚"',
    '<TextBlock Grid.Row="0" Grid.Column="1" Text="SCL"',
    "表头 输入引脚 -> SCL")

rep('<TextBlock Grid.Row="0" Grid.Column="3" Text="共享来源"',
    '<TextBlock Grid.Row="0" Grid.Column="3" Text="SDA"',
    "表头 共享来源 -> SDA")

# 2) 删除 BootHint 卡片（"IMU固件：BMI160默认接在…" 就显示在这里）
rep('''                <Border Background="{DynamicResource BrushWarningBg}" BorderBrush="{DynamicResource BrushWarningBorder}" BorderThickness="1" CornerRadius="8" Padding="12,10" Margin="0,0,0,18">
                    <TextBlock x:Name="BootHintTextBlock"
                               Text="如果刷写失败，请先按住 BOOT，点一下 RESET，松开 BOOT 后再继续刷写。"
                               Foreground="{DynamicResource BrushWarningText}"
                               FontSize="13"
                               TextWrapping="Wrap" />
                </Border>

''', "", "删除 BootHint 卡片")

X.write_text(t, encoding="utf-8")

# 3) 代码里对 BootHintTextBlock 的赋值要拿掉（控件已不存在）
c = CS.read_text(encoding="utf-8")
old = '''        BootHintTextBlock.Text = string.IsNullOrWhiteSpace(bootHint)
            ? "如果设备没有自动进入下载模式，请按住 BOOT，轻按一次 RESET，再松开 BOOT。"
            : bootHint;
'''
if c.count(old) != 1:
    raise SystemExit("cs boothint count=" + str(c.count(old)))
c = c.replace(old, "", 1)
CS.write_text(c, encoding="utf-8")
print("patched: 去掉 BootHintTextBlock 赋值")
