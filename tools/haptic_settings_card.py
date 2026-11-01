from pathlib import Path

# ---------- 1) XAML：在"手指滤波与算法设置"卡片前插入"手套震动设置" ----------
p = Path("src/OpenFinger.Control/Pages/CalibrationPage.xaml")
t = p.read_text(encoding="utf-8")
anchor = '                        <TextBlock Text="手指滤波与算法设置" Style="{StaticResource SectionTitleStyle}" Margin="0,0,0,18" />'
if t.count(anchor) != 1:
    raise SystemExit("xaml anchor count=" + str(t.count(anchor)))

# 找到该 TextBlock 所在 Border 的起始（往上找 <Border）
lines = t.splitlines(keepends=True)
idx = None
for i, l in enumerate(lines):
    if '手指滤波与算法设置' in l:
        idx = i
        break
border_start = None
for j in range(idx, max(idx-6, -1), -1):
    if lines[j].strip().startswith('<Border'):
        border_start = j
        break
if border_start is None:
    raise SystemExit("找不到卡片起始 Border")
indent = lines[border_start][:len(lines[border_start])-len(lines[border_start].lstrip())]

card = '''<Border Style="{StaticResource CardBorderStyle}" Margin="0,0,0,16">
    <StackPanel>
        <TextBlock Text="手套震动设置" Style="{StaticResource SectionTitleStyle}" Margin="0,0,0,18" />

        <Grid>
            <Grid.ColumnDefinitions>
                <ColumnDefinition Width="*" />
                <ColumnDefinition Width="16" />
                <ColumnDefinition Width="*" />
            </Grid.ColumnDefinitions>

            <StackPanel Grid.Column="0">
                <TextBlock Text="震动强度" Style="{StaticResource InputLabelStyle}" Margin="0" />
                <TextBlock x:Name="HapticDutyValueText"
                           Text="中（200）"
                           Foreground="{DynamicResource BrushSubText}"
                           FontSize="12"
                           Margin="0,4,0,10" />
                <Slider x:Name="HapticDutySlider"
                        Minimum="150"
                        Maximum="255"
                        TickFrequency="1"
                        IsSnapToTickEnabled="True"
                        Value="200"
                        ValueChanged="OnHapticSettingsChanged" />
            </StackPanel>

            <StackPanel Grid.Column="2">
                <TextBlock Text="震动时间" Style="{StaticResource InputLabelStyle}" Margin="0" />
                <TextBlock x:Name="HapticPulseValueText"
                           Text="中（200ms）"
                           Foreground="{DynamicResource BrushSubText}"
                           FontSize="12"
                           Margin="0,4,0,10" />
                <Slider x:Name="HapticPulseSlider"
                        Minimum="150"
                        Maximum="250"
                        TickFrequency="10"
                        IsSnapToTickEnabled="True"
                        Value="200"
                        ValueChanged="OnHapticSettingsChanged" />
            </StackPanel>
        </Grid>
    </StackPanel>
</Border>

'''
lines.insert(border_start, indent + card)
p.write_text("".join(lines), encoding="utf-8")
print("patched: XAML 新增 手套震动设置 卡片")

# ---------- 2) 代码后置：数值变化时通过 UDP 下发 ----------
p = Path("src/OpenFinger.Control/Pages/CalibrationPage.xaml.cs")
t = p.read_text(encoding="utf-8")
if "OnHapticSettingsChanged" not in t:
    anchor2 = "    public void SetAdvancedMode(bool enabled)"
    if t.count(anchor2) != 1:
        raise SystemExit("cs anchor count=" + str(t.count(anchor2)))
    code = '''    private bool _suppressHapticSettings;

    private void OnHapticSettingsChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressHapticSettings || HapticDutyValueText is null || HapticPulseValueText is null)
        {
            return;
        }

        var duty = (int)Math.Round(HapticDutySlider.Value);
        var pulse = (int)Math.Round(HapticPulseSlider.Value);

        HapticDutyValueText.Text = duty switch
        {
            <= 160 => $"低（{duty}）",
            >= 240 => $"高（{duty}）",
            _ => $"中（{duty}）",
        };
        HapticPulseValueText.Text = pulse switch
        {
            <= 160 => $"短（{pulse}ms）",
            >= 240 => $"长（{pulse}ms）",
            _ => $"中（{pulse}ms）",
        };

        GetOwnerWindow()?.ApplyHapticSettings(duty, pulse);
    }

    /// <summary>把界面上的震动参数同步到滑块（不改值时不会触发下发）。</summary>
    public void ApplyHapticSettings(int duty, int pulse)
    {
        if (HapticDutySlider is null || HapticPulseSlider is null)
        {
            return;
        }

        _suppressHapticSettings = true;
        try
        {
            if (duty is >= 150 and <= 255)
            {
                HapticDutySlider.Value = duty;
            }

            if (pulse is >= 150 and <= 250)
            {
                HapticPulseSlider.Value = pulse;
            }
        }
        finally
        {
            _suppressHapticSettings = false;
        }

        OnHapticSettingsChanged(this, null!);
    }

'''
    t = t.replace(anchor2, code + anchor2, 1)
    p.write_text(t, encoding="utf-8")
    print("patched: 代码后置 震动设置逻辑")

# ---------- 3) 后端：通过 UDP 下发 ----------
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")
if "ApplyHapticSettings(int duty" not in t:
    anchor3 = "    public void NotifyRoleEdited(DeviceVm? device)"
    if t.count(anchor3) != 1:
        raise SystemExit("backend anchor count=" + str(t.count(anchor3)))
    method = '''    /// <summary>把震动强度/时间通过 UDP 下发给当前设备（会存进设备 NVS）。</summary>
    public void ApplyHapticSettings(int duty, int pulseMs)
    {
        var device = _vm.SelectedDevice
            ?? (from item in _vm.Devices
                where !string.IsNullOrWhiteSpace(item.StaIp)
                let ip = item.StaIp
                orderby ip
                select item).FirstOrDefault();

        if (device is null)
        {
            return;
        }

        SendUdpConfig(device, $"OFADC_CFG haptic_duty={duty}&haptic_pulse_ms={pulseMs}");
    }

'''
    t = t.replace(anchor3, method + anchor3, 1)
    p.write_text(t, encoding="utf-8")
    print("patched: Backend ApplyHapticSettings")
