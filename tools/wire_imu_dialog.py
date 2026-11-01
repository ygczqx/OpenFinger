from pathlib import Path

B = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control" / "MainWindow.Backend.cs"
t = B.read_text(encoding="utf-8")

# 1) 在 StartFirmwareFlowAsync 里分流：IMU 包走 ImuSetupDialog
old = '''        var selectedTarget = _vm.FirmwareTarget;
        var selectedPackage = _vm.SelectedFirmwarePackage;
        bool? result;
        _suspendFirmwareSelectionSync = true;
        try
        {'''
new = '''        // IMU 固件用专用对话框（只含 IMU 配置），其它固件仍用原来的准备刷写对话框
        if (!string.IsNullOrWhiteSpace(forcedPackageId)
            && forcedPackageId.Contains("-imu-", StringComparison.OrdinalIgnoreCase))
        {
            var imuDialog = new ImuSetupDialog(_vm, package.Summary) { Owner = this };
            if (imuDialog.ShowDialog() != true)
            {
                SetPinnedStatusLine("已取消刷写。", 3);
                return;
            }

            _vm.FirmwareImuSda = imuDialog.ImuSda;
            _vm.FirmwareImuScl = imuDialog.ImuScl;
            _vm.FirmwareImuHz = imuDialog.ImuHz;
            _vm.FirmwareImuMap = imuDialog.ImuMap;

            RefreshUiFromState();
            await FlashSelectedFirmwarePackageAsync(package);
            await ApplyImuConfigAfterFlashAsync();
            return;
        }

        var selectedTarget = _vm.FirmwareTarget;
        var selectedPackage = _vm.SelectedFirmwarePackage;
        bool? result;
        _suspendFirmwareSelectionSync = true;
        try
        {'''
if t.count(old) != 1:
    raise SystemExit("flow anchor count=" + str(t.count(old)))
t = t.replace(old, new, 1)
print("patched: IMU 分支")

# 2) 新增刷后下发 IMU 配置的方法（放在 ApplyRuntimeFirmwareConfigAsync 后面）
old2 = '''    private static bool ShouldSkipPostFlashRuntimeConfig(FirmwarePackageVm package, FirmwareConfig firmwareConfig)'''
new2 = '''    /// <summary>IMU 固件刷完后，把 SDA/SCL/频率/轴向映射单独下发（OFADC_CFG 已支持这些参数）。</summary>
    private async Task ApplyImuConfigAfterFlashAsync()
    {
        var port = _vm.FirmwarePort;
        if (string.IsNullOrWhiteSpace(port))
        {
            AppendFriendlyFirmwareLine("没有可用的串口，IMU 配置未下发。");
            return;
        }

        var command =
            $"OFADC_CFG imu_sda={_vm.FirmwareImuSda}&imu_scl={_vm.FirmwareImuScl}" +
            $"&imu_hz={_vm.FirmwareImuHz}&imu_map={_vm.FirmwareImuMap}";

        try
        {
            SetFirmwareBusy(true, "正在写入 IMU 配置...");
            await OpenFingerWire.SendSerialCommandAsync(port, command);
            AppendFriendlyFirmwareLine(
                $"IMU 配置已下发：SDA={_vm.FirmwareImuSda} SCL={_vm.FirmwareImuScl} " +
                $"{_vm.FirmwareImuHz}Hz 映射={_vm.FirmwareImuMap}");
        }
        catch (Exception ex)
        {
            AppendFriendlyFirmwareLine($"IMU 配置下发失败（固件本身已刷入）: {ex.Message}");
        }
        finally
        {
            SetFirmwareBusy(false, null);
        }
    }

    private static bool ShouldSkipPostFlashRuntimeConfig(FirmwarePackageVm package, FirmwareConfig firmwareConfig)'''
if t.count(old2) != 1:
    raise SystemExit("helper anchor count=" + str(t.count(old2)))
t = t.replace(old2, new2, 1)
print("patched: ApplyImuConfigAfterFlashAsync")

B.write_text(t, encoding="utf-8")
print("done")
