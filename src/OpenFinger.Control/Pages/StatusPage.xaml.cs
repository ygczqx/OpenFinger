namespace OpenFinger.Control.Pages;

public partial class StatusPage : UserControl
{
    private bool _suppressAdvancedToggle;

    public StatusPage()
    {
        InitializeComponent();
    }

    public void UpdateStatus(DiagnosticsDashboardState state)
    {
        ApplyCard(KitStatusBorder, KitStatusText, KitDetailText, state.OpenFingerKit, state.OpenFingerKitDetail);
        ApplyCard(SteamVrStatusBorder, SteamVrStatusText, SteamVrDetailText, state.SteamVr, state.SteamVrDetail);
        ApplyCard(DeviceCommStatusBorder, DeviceCommStatusText, DeviceCommDetailText, state.DeviceComm, state.DeviceCommDetail);

        // OpenFingerKit 的独立开关：文案跟随实际进程状态，和 SteamVR 的启动流程无关。
        KitToggleButton.Content = GetOwnerWindow()?.IsBridgeRunning() == true
            ? "停止 OpenFingerKit"
            : "启动 OpenFingerKit";
    }

    public void SetAdvancedMode(bool enabled)
    {
        _suppressAdvancedToggle = true;
        try
        {
            AdvancedModeToggle.IsChecked = enabled;
        }
        finally
        {
            _suppressAdvancedToggle = false;
        }
    }

    /// <summary>
    /// 手部角色模式：claim_hand_role=true → 手套（OpenFinger 虚拟手驱动手指）；
    /// false → 手柄（角色归真实控制器，按键/摇杆原生可用）。
    /// </summary>
    public void SetHandRoleMode(bool claimHandRole)
    {
        StatusHeader.Title = claimHandRole ? "当前状态为：手套" : "当前状态为：手柄";
        HandRoleModeButton.Content = claimHandRole ? "切换为手柄" : "切换为手套";
        HandRoleModeButton.ToolTip = claimHandRole
            ? "当前由 OpenFinger 手套驱动右手手指；点击后把右手角色交还真实手柄（按键/摇杆原生可用）"
            : "当前右手角色归真实手柄（按键/摇杆原生可用）；点击后改由 OpenFinger 手套驱动手指";
    }

    private async void OnToggleHandRoleModeClick(object sender, RoutedEventArgs e)
    {
        var owner = GetOwnerWindow();
        if (owner is not null)
        {
            await owner.ToggleHandRoleModeAsync();
        }
    }

    private MainWindow? GetOwnerWindow()
    {
        return Window.GetWindow(this) as MainWindow;
    }

    private void OnAdvancedModeChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressAdvancedToggle)
        {
            return;
        }

        GetOwnerWindow()?.SetAdvancedMode(AdvancedModeToggle.IsChecked == true);
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        var owner = GetOwnerWindow();
        if (owner is not null)
        {
            await owner.RefreshAllAsync(forceSerialProbe: true);
        }
    }

    private async void OnStartSteamVrClick(object sender, RoutedEventArgs e)
    {
        var owner = GetOwnerWindow();
        if (owner is not null)
        {
            await owner.StartSteamVrAsync();
        }
    }

    private async void OnRestartSteamVrClick(object sender, RoutedEventArgs e)
    {
        var owner = GetOwnerWindow();
        if (owner is not null)
        {
            await owner.RestartSteamVrAsync();
        }
    }

    private async void OnToggleKitClick(object sender, RoutedEventArgs e)
    {
        var owner = GetOwnerWindow();
        if (owner is not null)
        {
            await owner.ToggleBridgeAsync();
        }
    }

    private void OnRepairConfigClick(object sender, RoutedEventArgs e)
    {
        GetOwnerWindow()?.RepairConfig();
    }

    private void OnOpenConfigClick(object sender, RoutedEventArgs e)
    {
        GetOwnerWindow()?.OpenConfig();
    }

    private void OnClearLogClick(object sender, RoutedEventArgs e)
    {
        GetOwnerWindow()?.ClearAllLogs();
    }

    private static void ApplyCard(Border border, TextBlock title, TextBlock detail, StatusBadge badge, string detailText)
    {
        border.Background = UiTonePalette.Card(badge.Tone);
        border.BorderBrush = UiTonePalette.Edge(badge.Tone);
        border.BorderThickness = badge.Tone == UiTone.Neutral ? new Thickness(1) : new Thickness(1.25);
        title.Text = badge.Text;
        title.Foreground = UiTonePalette.Text(badge.Tone);
        detail.Text = detailText;
    }
}
