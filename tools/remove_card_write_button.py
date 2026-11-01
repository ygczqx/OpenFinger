from pathlib import Path

# 1) 删除卡片上的"写入配置"按钮
x = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml")
t = x.read_text(encoding="utf-8")
old_btn = '''                                                        <Button Style="{StaticResource PrimaryButtonStyle}"
                                                                Margin="0,0,10,10"
                                                                Content="写入配置"
                                                                Tag="{Binding}"
                                                                Click="OnProvisionDeviceClick" />
'''
if t.count(old_btn) != 1:
    # 打印附近内容便于定位
    idx = t.find('OnProvisionDeviceClick')
    print("未匹配，附近内容：")
    print(t[max(0,idx-400):idx+120])
    raise SystemExit("button anchor count=" + str(t.count(old_btn)))
x.write_text(t.replace(old_btn, "", 1), encoding="utf-8")
print("patched: 删除卡片上的 写入配置 按钮")

# 2) 删除对应处理函数
c = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml.cs")
t = c.read_text(encoding="utf-8")
start = t.find("    private async void OnProvisionDeviceClick")
if start < 0:
    print("处理函数已不存在")
else:
    end = t.find("\n    }\n", start)
    if end < 0:
        raise SystemExit("handler end not found")
    end += len("\n    }\n")
    t = t[:start] + t[end:]
    c.write_text(t, encoding="utf-8")
    print("patched: 删除 OnProvisionDeviceClick")

# 3) 确认卡片按钮只剩 识别/固件刷写/删除记录
left = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml").read_text(encoding="utf-8")
print("剩余 OnProvisionDeviceClick 引用:", left.count("OnProvisionDeviceClick"))
