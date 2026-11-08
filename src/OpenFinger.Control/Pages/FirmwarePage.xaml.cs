using System;
namespace OpenFinger.Control.Pages;

public partial class FirmwarePage : UserControl
{
    public FirmwarePage()
    {
        InitializeComponent();
    }

    public void UpdateDashboard(FirmwareDashboardState state)
    {
        FirmwareCatalogStatusText.Text = state.CatalogStatus;
        CurrentFirmwareField.Value = state.CurrentFirmwareText;
        TargetFirmwareField.Value = state.TargetFirmwareText;
        SetAdvancedMode(state.ShowAdvanced);
        SetProgressState(state.Busy, state.ProgressText);
    }

    public void SetProgressState(bool busy, string? text)
    {
        FirmwareProgressBar.IsIndeterminate = busy;
        FirmwareProgressBar.Value = busy ? 0 : 1;
        FirmwareProgressTextBlock.Text = string.IsNullOrWhiteSpace(text) ? "等待开始" : text;
        StartFlashButton.IsEnabled = !busy;
        RefreshCatalogButton.IsEnabled = !busy;
        RefreshPortsButton.IsEnabled = !busy;
        ReverifyButton.IsEnabled = !busy;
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

    public void SetAdvancedMode(bool enabled)
    {
        AdvancedOptionsPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        RawLogPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private MainWindow? GetOwnerWindow()
    {
        return Window.GetWindow(this) as MainWindow;
    }

    private async void OnStartFlashClick(object sender, RoutedEventArgs e)
    {
        var owner = GetOwnerWindow();
        if (owner is not null)
        {
            await owner.StartFirmwareFlowAsync();
        }
    }

    private async void OnRefreshCatalogClick(object sender, RoutedEventArgs e)
    {
        var owner = GetOwnerWindow();
        if (owner is not null)
        {
            await owner.RefreshFirmwareCatalogAsync(forceReload: true);
        }
    }

    private async void OnRefreshPortsClick(object sender, RoutedEventArgs e)
    {
        var owner = GetOwnerWindow();
        if (owner is not null)
        {
            await owner.RefreshFirmwarePortsOnlyAsync();
        }
    }

    private async void OnReverifyClick(object sender, RoutedEventArgs e)
    {
        var owner = GetOwnerWindow();
        if (owner is not null)
        {
            await owner.ReverifySelectedFirmwareAsync();
        }
    }

    private void OnClearLogClick(object sender, RoutedEventArgs e)
    {
        GetOwnerWindow()?.ClearAllLogs();
    }

    private void OnFirmwarePackageChanged(object sender, SelectionChangedEventArgs e)
    {
        GetOwnerWindow()?.NotifyFirmwarePackageSelectionChanged();
    }
}
