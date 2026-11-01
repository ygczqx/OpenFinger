from pathlib import Path
X = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml")
CS = Path("src/OpenFinger.Control/FirmwareSetupDialog.xaml.cs")

t = X.read_text(encoding="utf-8")
old = '''                        <Border BorderBrush="{DynamicResource BrushInfoBorder}"
                                BorderThickness="1"
                                Background="{DynamicResource BrushPrimarySoft}"
                                CornerRadius="10"
                                Padding="12"
                                Margin="0,0,0,14">
                            <TextBlock x:Name="BoardAdcHintTextBlock"
                                       Text="手指、摇杆轴和电池检测用 ADC：候选统一为 GPIO1~13。能不能真的当 ADC 用取决于芯片和接线，选错会读不到数据。"
                                       Foreground="{DynamicResource BrushInfoText}"
                                       FontSize="12.5"
                                       TextWrapping="Wrap" />
                        </Border>

'''
if t.count(old) != 1:
    raise SystemExit("xaml count=" + str(t.count(old)))
t = t.replace(old, "", 1)
X.write_text(t, encoding="utf-8")
print("patched: 删除 BoardAdcHint 卡片")

c = CS.read_text(encoding="utf-8")
old2 = "        BoardAdcHintTextBlock.Text = BuildBoardAdcHint(_target);\n"
if c.count(old2) != 1:
    raise SystemExit("cs count=" + str(c.count(old2)))
c = c.replace(old2, "", 1)
CS.write_text(c, encoding="utf-8")
print("patched: 去掉 BoardAdcHintTextBlock 赋值")

# BuildBoardAdcHint 变成未使用，一并去掉以免警告
lines = c.splitlines(keepends=True)
start = next((i for i, l in enumerate(lines) if "private static string BuildBoardAdcHint" in l), None)
if start is not None:
    end = start
    depth = 0
    while end < len(lines):
        depth += lines[end].count("{") - lines[end].count("}")
        if depth == 0 and "}" in lines[end] and end > start:
            break
        end += 1
    # 连同前面的注释行一起删
    while start > 0 and lines[start-1].strip().startswith("//"):
        start -= 1
    del lines[start:end+1]
    CS.write_text("".join(lines), encoding="utf-8")
    print("patched: 删除未使用的 BuildBoardAdcHint")
