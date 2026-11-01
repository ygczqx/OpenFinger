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
