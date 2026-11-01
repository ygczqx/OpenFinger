namespace OpenFinger.Control.Pages;

public partial class StatusPage : UserControl
{
    private bool _suppressAdvancedToggle;
    private bool _suppressControllerStyleEvents;

    public StatusPage()
    {
        InitializeComponent();
        ControllerStyleComboBox.ItemsSource = ControllerStyleCatalog.Options;
    }

    public void UpdateStatus(DiagnosticsDashboardState state)
    {
        ApplyCard(KitStatusBorder, KitStatusText, KitDetailText, state.OpenFingerKit, state.OpenFingerKitDetail);
        ApplyCard(SteamVrStatusBorder, SteamVrStatusText, SteamVrDetailText, state.SteamVr, state.SteamVrDetail);
        ApplyCard(DriverStatusBorder, DriverStatusText, DriverDetailText, state.Driver, state.DriverDetail);
        ApplyCard(DeviceCommStatusBorder, DeviceCommStatusText, DeviceCommDetailText, state.DeviceComm, state.DeviceCommDetail);

        // OpenFingerKit 的独立开关：文案跟随实际进程状态，和 SteamVR 的启动流程无关。
        KitToggleButton.Content = GetOwnerWindow()?.IsBridgeRunning() == true
            ? "停止 OpenFingerKit"
            : "启动 OpenFingerKit";

        UpdateDriverButton.Content = state.DriverActionLabel;
        RemoveDriverButton.IsEnabled = state.DriverInstalled;
        FriendlyLogTextBox.Text = state.FriendlyLog;
        RawLogTextBox.Text = state.RawLog;
        UpdateControllerStyleEditors(state.ControllerStyle);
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

        AdvancedPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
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

    private void UpdateControllerStyleEditors(ControllerStyleDashboardState state)
    {
        _suppressControllerStyleEvents = true;
        try
        {
            ControllerStyleComboBox.SelectedValue = state.StyleId;
            ControllerStyleLabelTextBlock.Text = string.IsNullOrWhiteSpace(state.Label) ? "未设置" : state.Label;
            ControllerStylePreviewTextBlock.Text = state.PreviewText;
        }
        finally
        {
            _suppressControllerStyleEvents = false;
        }
    }

    private MainWindow? GetOwnerWindow()
    {
        return Window.GetWindow(this) as MainWindow;
    }

    private async void OnToggleHandRoleModeClick(object sender, RoutedEventArgs e)
    {
        var owner = GetOwnerWindow();
        if (owner is not null)
        {
            await owner.ToggleHandRoleModeAsync();
        }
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

    private async void OnUpdateDriverClick(object sender, RoutedEventArgs e)
    {
        var owner = GetOwnerWindow();
        if (owner is not null)
        {
            await owner.UpdateSteamVrDriverAsync();
        }
    }

    private async void OnRemoveDriverClick(object sender, RoutedEventArgs e)
    {
        var owner = GetOwnerWindow();
        if (owner is not null)
        {
            await owner.RemoveSteamVrDriverAsync();
        }
    }

    private void OnControllerStylePresetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressControllerStyleEvents)
        {
            return;
        }

        if (sender is ComboBox { SelectedValue: string value })
        {
            GetOwnerWindow()?.SetControllerStylePreset(value);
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
