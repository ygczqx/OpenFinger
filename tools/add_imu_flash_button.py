from pathlib import Path

CTL = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control"


def patch(path, old, new, label):
    t = path.read_text(encoding="utf-8")
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    path.write_text(t.replace(old, new, 1), encoding="utf-8")
    print("patched:", label)


# ---------- 1) XAML：在"开始刷写"右侧加同色按钮 ----------
patch(CTL / "Pages" / "FirmwarePage.xaml",
      '''                <Button x:Name="StartFlashButton" Style="{StaticResource PrimaryButtonStyle}" Margin="0,0,12,0" Content="开始刷写" Click="OnStartFlashClick" />''',
      '''                <Button x:Name="StartFlashButton" Style="{StaticResource PrimaryButtonStyle}" Margin="0,0,12,0" Content="开始刷写" Click="OnStartFlashClick" />
                <Button x:Name="ImuFlashButton" Style="{StaticResource PrimaryButtonStyle}" Margin="0,0,12,0" Content="IMU刷写" Click="OnImuFlashClick" />''',
      "XAML IMU刷写 按钮")

# ---------- 2) 页面代码：点击处理 + busy 状态 ----------
patch(CTL / "Pages" / "FirmwarePage.xaml.cs",
      '''    private async void OnRefreshCatalogClick(object sender, RoutedEventArgs e)''',
      '''    // IMU 刷写：强制使用 IMU 固件包（ofc-esp32s3-imu-0.1.0），其余流程与正常刷写一致
    private async void OnImuFlashClick(object sender, RoutedEventArgs e)
    {
        var owner = GetOwnerWindow();
        if (owner is not null)
        {
            await owner.StartFirmwareFlowAsync(ForcedImuPackageId);
        }
    }

    private const string ForcedImuPackageId = "ofc-esp32s3-imu-0.1.0";

    private async void OnRefreshCatalogClick(object sender, RoutedEventArgs e)''',
      "页面 OnImuFlashClick")

patch(CTL / "Pages" / "FirmwarePage.xaml.cs",
      "        StartFlashButton.IsEnabled = !busy;",
      "        StartFlashButton.IsEnabled = !busy;\n        ImuFlashButton.IsEnabled = !busy;",
      "页面 busy 状态")

# ---------- 3) 后端：支持强制固件包 ----------
patch(CTL / "MainWindow.Backend.cs",
      '''    public async Task StartFirmwareFlowAsync()
    {
        await RefreshPortsAsync();
        if (string.IsNullOrWhiteSpace(_vm.FirmwarePort))
        {
            SetPinnedStatusLine("请先在固件页选择刷写串口。", 4);
            return;
        }

        var package = ResolveSelectedFirmwarePackage();''',
      '''    /// <param name="forcedPackageId">不为空时强制使用该固件包（例如 IMU 刷写按钮）。</param>
    public async Task StartFirmwareFlowAsync(string? forcedPackageId = null)
    {
        await RefreshPortsAsync();
        if (string.IsNullOrWhiteSpace(_vm.FirmwarePort))
        {
            SetPinnedStatusLine("请先在固件页选择刷写串口。", 4);
            return;
        }

        if (!string.IsNullOrWhiteSpace(forcedPackageId))
        {
            var forced = _vm.FirmwarePackages.FirstOrDefault(p =>
                string.Equals(p.Id, forcedPackageId, StringComparison.OrdinalIgnoreCase));

            if (forced is null)
            {
                SetPinnedStatusLine($"没有找到固件包 {forcedPackageId}，请先刷新固件包列表。", 5);
                return;
            }

            _vm.SelectedFirmwarePackage = forced;
            SetPinnedStatusLine($"已切换到固件包：{forced.DisplayName}", 3);
        }

        var package = ResolveSelectedFirmwarePackage();''',
      "后端 forcedPackageId")

print("done")
