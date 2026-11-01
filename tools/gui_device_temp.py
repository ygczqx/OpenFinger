from pathlib import Path

CTL = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control"


def patch(path, old, new, label):
    t = path.read_text(encoding="utf-8")
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    path.write_text(t.replace(old, new, 1), encoding="utf-8")
    print("patched:", label)


# ---------- 1) DTO：解析 chip_temp_c ----------
frt = CTL / "Core" / "FirmwareRuntimeTools.cs"
patch(frt, "    public int BatteryMillivolts { get; set; } = -1;",
      "    public int BatteryMillivolts { get; set; } = -1;\n    public int ChipTempC { get; set; } = int.MinValue;",
      "DTO 字段")

patch(frt, '            BatteryMillivolts = GetInt(root, "battery_mv", -1),',
      '            BatteryMillivolts = GetInt(root, "battery_mv", -1),\n            ChipTempC = GetInt(root, "chip_temp_c", int.MinValue),',
      "DTO 解析")

# ---------- 2) DiscoveryDevice 字段 ----------
dr = CTL / "Core" / "DiscoveryRuntime.cs"
patch(dr, "    public int BatteryMillivolts { get; set; } = -1;",
      "    public int BatteryMillivolts { get; set; } = -1;\n    public int ChipTempC { get; set; } = int.MinValue;",
      "DiscoveryDevice 字段")

# ---------- 3) DeviceVm：温度文本 ----------
vm = CTL / "Core" / "ViewModels.cs"
patch(vm, '    private string _batteryVoltageText = "--";',
      '    private string _batteryVoltageText = "--";\n    private string _chipTempText = "--";',
      "VM 字段")

patch(vm, "    public string BatteryVoltageText { get => _batteryVoltageText; set => SetProperty(ref _batteryVoltageText, value); }",
      '    public string BatteryVoltageText { get => _batteryVoltageText; set => SetProperty(ref _batteryVoltageText, value); }\n\n    public string ChipTempText { get => _chipTempText; set => SetProperty(ref _chipTempText, value); }',
      "VM 属性")

# ---------- 4) Backend：状态→设备、快照、同步 ----------
b = CTL / "MainWindow.Backend.cs"
patch(b, "        device.BatteryMillivolts = status.BatteryMillivolts;",
      "        device.BatteryMillivolts = status.BatteryMillivolts;\n        device.ChipTempC = status.ChipTempC;",
      "状态→设备")

patch(b, "            BatteryVoltageText = BuildBatteryVoltageText(device.BatteryAvailable, device.BatteryMillivolts),",
      "            BatteryVoltageText = BuildBatteryVoltageText(device.BatteryAvailable, device.BatteryMillivolts),\n            ChipTempText = BuildChipTempText(device.ChipTempC),",
      "快照")

patch(b, "        target.BatteryVoltageText = snapshot.BatteryVoltageText;",
      "        target.BatteryVoltageText = snapshot.BatteryVoltageText;\n        target.ChipTempText = snapshot.ChipTempText;",
      "同步")

patch(b, "    private static string BuildBatteryVoltageText(bool available, int millivolts)",
'''    private static string BuildChipTempText(int chipTempC)
    {
        return chipTempC == int.MinValue || chipTempC == 0 ? "--" : $"{chipTempC} °C";
    }

    private static string BuildBatteryVoltageText(bool available, int millivolts)''',
      "BuildChipTempText")

# ---------- 5) 设备页：电量/电压下面加温度 ----------
x = CTL / "Pages" / "DevicesPage.xaml"
patch(x, '''                                                    <Grid Margin="0,0,0,14">
                                                        <Grid.ColumnDefinitions>
                                                            <ColumnDefinition Width="*" />
                                                            <ColumnDefinition Width="*" />
                                                        </Grid.ColumnDefinitions>
                                                        <StackPanel Grid.Column="0">
                                                            <TextBlock Text="电量" Foreground="{DynamicResource BrushSubText}" FontSize="11.5" />
                                                            <TextBlock Text="{Binding BatterySummary}" Foreground="{DynamicResource BrushText}" FontWeight="SemiBold" TextWrapping="Wrap" />
                                                        </StackPanel>
                                                        <StackPanel Grid.Column="1">
                                                            <TextBlock Text="电压" Foreground="{DynamicResource BrushSubText}" FontSize="11.5" />
                                                            <TextBlock Text="{Binding BatteryVoltageText}" Foreground="{DynamicResource BrushText}" FontWeight="SemiBold" TextWrapping="Wrap" />
                                                        </StackPanel>
                                                    </Grid>''',
'''                                                    <Grid Margin="0,0,0,14">
                                                        <Grid.ColumnDefinitions>
                                                            <ColumnDefinition Width="*" />
                                                            <ColumnDefinition Width="*" />
                                                        </Grid.ColumnDefinitions>
                                                        <StackPanel Grid.Column="0">
                                                            <TextBlock Text="电量" Foreground="{DynamicResource BrushSubText}" FontSize="11.5" />
                                                            <TextBlock Text="{Binding BatterySummary}" Foreground="{DynamicResource BrushText}" FontWeight="SemiBold" TextWrapping="Wrap" />
                                                        </StackPanel>
                                                        <StackPanel Grid.Column="1">
                                                            <TextBlock Text="电压" Foreground="{DynamicResource BrushSubText}" FontSize="11.5" />
                                                            <TextBlock Text="{Binding BatteryVoltageText}" Foreground="{DynamicResource BrushText}" FontWeight="SemiBold" TextWrapping="Wrap" />
                                                        </StackPanel>
                                                    </Grid>

                                                    <Grid Margin="0,0,0,14">
                                                        <Grid.ColumnDefinitions>
                                                            <ColumnDefinition Width="*" />
                                                            <ColumnDefinition Width="*" />
                                                        </Grid.ColumnDefinitions>
                                                        <StackPanel Grid.Column="0">
                                                            <TextBlock Text="温度" Foreground="{DynamicResource BrushSubText}" FontSize="11.5" />
                                                            <TextBlock Text="{Binding ChipTempText}" Foreground="{DynamicResource BrushText}" FontWeight="SemiBold" TextWrapping="Wrap" />
                                                        </StackPanel>
                                                    </Grid>''',
      "设备页加温度行")

print("done")
