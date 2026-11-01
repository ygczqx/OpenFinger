from pathlib import Path

# 1) XAML: 在"清空日志"前加"固件擦除"
x = Path("src/OpenFinger.Control/Pages/FirmwarePage.xaml")
t = x.read_text(encoding="utf-8")
old = '                            <Button x:Name="ClearLogButton" Style="{StaticResource SecondaryButtonStyle}" Content="清空日志" Click="OnClearLogClick" />'
new = ('                            <Button x:Name="EraseFlashButton" Style="{StaticResource SecondaryButtonStyle}" Margin="0,0,12,0" Content="固件擦除" Click="OnEraseFlashClick" />\n'
       '                            <Button x:Name="ClearLogButton" Style="{StaticResource SecondaryButtonStyle}" Content="清空日志" Click="OnClearLogClick" />')
if t.count(old) != 1:
    raise SystemExit("xaml anchor count=" + str(t.count(old)))
x.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: FirmwarePage.xaml (固件擦除 button)")

# 2) code-behind: 处理函数
c = Path("src/OpenFinger.Control/Pages/FirmwarePage.xaml.cs")
t = c.read_text(encoding="utf-8")
anchor = "    private void OnClearLogClick(object sender, RoutedEventArgs e)"
if t.count(anchor) != 1:
    raise SystemExit("cs anchor count=" + str(t.count(anchor)))
handler = '''    private async void OnEraseFlashClick(object sender, RoutedEventArgs e)
    {
        var owner = GetOwnerWindow();
        if (owner is null)
        {
            return;
        }

        var confirm = MessageBox.Show(
            owner,
            "固件擦除会把设备上的固件、Wi-Fi 配置和引脚配置全部清除，\\n擦除后必须重新刷写固件才能使用。\\n\\n确定要继续吗？",
            "固件擦除",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        await owner.EraseDeviceFlashAsync();
    }

'''
t = t.replace(anchor, handler + anchor, 1)
c.write_text(t, encoding="utf-8")
print("patched: FirmwarePage.xaml.cs (OnEraseFlashClick)")

# 3) backend: 实际执行擦除
b = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = b.read_text(encoding="utf-8")
anchor2 = "    private async Task FlashSelectedFirmwarePackageAsync(FirmwarePackageVm package)"
if t.count(anchor2) != 1:
    raise SystemExit("backend anchor count=" + str(t.count(anchor2)))
method = '''    /// <summary>
    /// 固件擦除：调用随程序分发的 espflash 执行 erase-flash，清空整片 Flash。
    /// 擦除后固件、Wi-Fi、引脚配置都会丢失，必须重新刷写。
    /// </summary>
    public async Task EraseDeviceFlashAsync()
    {
        var port = _vm.FirmwarePort;
        if (string.IsNullOrWhiteSpace(port))
        {
            AppendFriendlyFirmwareLine("没有可用的设备串口，无法擦除。");
            return;
        }

        var espflash = FirmwareTools.ResolveEspFlashPath();
        if (espflash is null)
        {
            AppendFriendlyFirmwareLine("找不到 espflash.exe，无法执行固件擦除。");
            return;
        }

        SetFirmwareBusy(true, "正在擦除设备 Flash...");
        AppendFriendlyFirmwareLine($"开始擦除 {port}（整片 Flash）...");
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = espflash,
                Arguments = $"erase-flash --port {port} --chip esp32s3",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            using var process = System.Diagnostics.Process.Start(psi);
            if (process is null)
            {
                AppendFriendlyFirmwareLine("无法启动 espflash。");
                return;
            }

            var stdout = await process.StandardOutput.ReadToEndAsync();
            var stderr = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();

            foreach (var line in (stdout + "\\n" + stderr).Split('\\n', StringSplitOptions.RemoveEmptyEntries))
            {
                AppendFriendlyFirmwareLine(line.Trim());
            }

            AppendFriendlyFirmwareLine(process.ExitCode == 0
                ? "固件擦除完成。设备现在是空片，请重新刷写固件。"
                : $"固件擦除失败（退出码 {process.ExitCode}）。");
        }
        catch (Exception ex)
        {
            AppendFriendlyFirmwareLine($"固件擦除失败: {ex.Message}");
        }
        finally
        {
            SetFirmwareBusy(false, "就绪");
        }
    }

'''
t = t.replace(anchor2, method + anchor2, 1)
b.write_text(t, encoding="utf-8")
print("patched: MainWindow.Backend.cs (EraseDeviceFlashAsync)")
