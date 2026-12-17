using System;
using System.Windows.Threading;
using OpenFinger.Control.Controls;

namespace OpenFinger.Control.Pages;

public partial class FirmwarePage : UserControl
{
    /// <summary>用户点了 IMU 面板或 POT 面板的「读取配置」。</summary>
    public event EventHandler? ReadPinConfigRequested;

    /// <summary>「固件写入」：刷写固件（含配置下发）。</summary>
    public event EventHandler? FlashFirmwareRequested;

    /// <summary>「引脚配置写入」：只下发引脚配置，不写固件。</summary>
    public event EventHandler? WritePinConfigRequested;

    /// <summary>用户在引脚卡片上点了「POT引脚配置 / IMU引脚配置」按钮。</summary>
    public event EventHandler<bool>? PinConfigModeRequested;

    /// <summary>「验证设备」：重新读取板子固件信息。</summary>
    public event EventHandler? ReverifyRequested;

    /// <summary>「清空日志」：清空刷写过程记录。</summary>
    public event EventHandler? ClearLogRequested;

    /// <summary>当前引脚配置卡片显示的是 IMU 还是 POT。</summary>
    public bool IsImuMode { get; private set; }

    /// <summary>用户点了串口下拉底部的「显示全部串口 / 自动显示ESP相关串口」。</summary>
    public event EventHandler? PortModeSwitchRequested;

    public FirmwarePage()
    {
        InitializeComponent();

        ImuPinPanel.ReadConfigRequested += (_, _) => ReadPinConfigRequested?.Invoke(this, EventArgs.Empty);
        PotPinPanel.ReadConfigRequested += (_, _) => ReadPinConfigRequested?.Invoke(this, EventArgs.Empty);

        ImuPinPanel.FlashFirmwareRequested += (_, _) => FlashFirmwareRequested?.Invoke(this, EventArgs.Empty);
        PotPinPanel.FlashFirmwareRequested += (_, _) => FlashFirmwareRequested?.Invoke(this, EventArgs.Empty);

        ImuPinPanel.WritePinConfigRequested += (_, _) => WritePinConfigRequested?.Invoke(this, EventArgs.Empty);
        PotPinPanel.WritePinConfigRequested += (_, _) => WritePinConfigRequested?.Invoke(this, EventArgs.Empty);

        ImuPinPanel.ReverifyRequested += (_, _) => ReverifyRequested?.Invoke(this, EventArgs.Empty);
        PotPinPanel.ReverifyRequested += (_, _) => ReverifyRequested?.Invoke(this, EventArgs.Empty);

        ImuPinPanel.ClearLogRequested += (_, _) => ClearLogRequested?.Invoke(this, EventArgs.Empty);
        PotPinPanel.ClearLogRequested += (_, _) => ClearLogRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 切换行在"按下"阶段就把事件吃掉：ComboBoxItem 收不到这个事件，
    /// 就不会选中自己、也不会关闭弹层 —— 这是下拉能"原地切换"的前提。
    /// </summary>
    private void OnPortModeSwitchMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        e.Handled = true;
    }

    /// <summary>同样在"抬起"阶段吃掉，并触发模式切换；弹层保持展开。</summary>
    private void OnPortModeSwitchMouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        e.Handled = true;
        PortModeSwitchRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnPotModeClick(object sender, RoutedEventArgs e) => PinConfigModeRequested?.Invoke(this, false);

    private void OnImuModeClick(object sender, RoutedEventArgs e) => PinConfigModeRequested?.Invoke(this, true);

    /// <summary>
    /// 按目标固件切换引脚配置卡片：IMU 显示 6 颗的 SDA/SCL/轴向，POT 显示手指/开关/外设引脚。
    /// isImu 由主窗口用 IsImuFirmwarePackage 判断后传进来。
    /// </summary>
    public void UpdatePinConfigMode(bool isImu)
    {
        IsImuMode = isImu;

        ImuPinPanel.Visibility = isImu ? Visibility.Visible : Visibility.Collapsed;
        PotPinPanel.Visibility = isImu ? Visibility.Collapsed : Visibility.Visible;

        PotModeButton.Style = (Style)FindResource(isImu ? "SecondaryButtonStyle" : "PrimaryButtonStyle");
        ImuModeButton.Style = (Style)FindResource(isImu ? "PrimaryButtonStyle" : "SecondaryButtonStyle");

        // 回报率下拉：POT 用 report_hz（30/60/90/120），IMU 用 imu_hz（50/100）
        PotRateComboBox.Visibility = isImu ? Visibility.Collapsed : Visibility.Visible;
        ImuRateComboBox.Visibility = isImu ? Visibility.Visible : Visibility.Collapsed;

        // 「恢复推荐」只对 POT 有意义（IMU 没有推荐引脚可恢复）。
        // 用 Hidden 而不是 Collapsed：保留占位，IMU 模式下"回报率 / 读取配置"
        // 的位置和 POT 完全一致，不会因为少了这个按钮而整体右移。
        ResetDefaultsButton.Visibility = isImu ? Visibility.Hidden : Visibility.Visible;
    }

    private void OnReadPinConfigClick(object sender, RoutedEventArgs e)
        => ReadPinConfigRequested?.Invoke(this, EventArgs.Empty);

    private void OnResetDefaultsClick(object sender, RoutedEventArgs e)
        => PotPinPanel.ResetToRecommended();

    /// <summary>IMU 引脚面板（主窗口读写配置用）。</summary>
    public ImuPinConfigPanel ImuPins => ImuPinPanel;

    /// <summary>POT 引脚面板（主窗口读写配置用）。</summary>
    public PotPinConfigPanel PotPins => PotPinPanel;

    public void UpdateDashboard(FirmwareDashboardState state)
    {
        // 状态为空时整块隐藏，避免界面上留一个空盒子
        FirmwareCatalogStatusText.Text = state.CatalogStatus ?? string.Empty;
        if (FirmwareCatalogStatusCard is not null)
        {
            FirmwareCatalogStatusCard.Visibility = string.IsNullOrWhiteSpace(state.CatalogStatus)
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        CurrentFirmwareField.Value = state.CurrentFirmwareText;
        SetProMode(state.ProMode);
        SetProgressState(state.Busy, state.ProgressText);
    }

    public void SetProgressState(bool busy, string? text)
    {
        FirmwareProgressBar.IsIndeterminate = busy;
        FirmwareProgressBar.Value = busy ? 0 : 1;
        FirmwareProgressTextBlock.Text = string.IsNullOrWhiteSpace(text) ? "等待开始" : text;

        // 操作按钮已下移到两个引脚配置面板里，两个面板都同步一下启用状态。
        PotPinPanel.SetActionButtonsEnabled(!busy);
        ImuPinPanel.SetActionButtonsEnabled(!busy);
    }

    public void SetProgressText(string text)
    {
        FirmwareProgressTextBlock.Text = text;
    }

    /// <summary>刷写过程中的真实进度（0~1）+ 文案。</summary>
    public void SetFlashProgress(double fraction, string? text)
    {
        var value = Math.Clamp(fraction, 0.0, 1.0);
        FirmwareProgressBar.IsIndeterminate = false;
        FirmwareProgressBar.Value = value;

        if (!string.IsNullOrWhiteSpace(text))
        {
            FirmwareProgressTextBlock.Text = $"{text}（{value * 100:0}%）";
        }
    }

    public void SetProMode(bool enabled)
    {
        // 高级覆写卡片已删除，这里只保留"原始刷写日志"的显隐
        RawLogPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private MainWindow? GetOwnerWindow()
    {
        return Window.GetWindow(this) as MainWindow;
    }

    private async void OnFirmwarePackageChanged(object sender, SelectionChangedEventArgs e)
    {
        GetOwnerWindow()?.NotifyFirmwarePackageSelectionChanged();
    }
}
