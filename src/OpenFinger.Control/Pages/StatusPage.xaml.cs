namespace OpenFinger.Control.Pages;

public partial class StatusPage : UserControl
{
    private bool _suppressControllerStyleEvents;
    private bool _driverInstalled;

    public StatusPage()
    {
        InitializeComponent();
        ControllerStyleComboBox.ItemsSource = ControllerStyleCatalog.Options;
    }

    public void UpdateStatus(DiagnosticsDashboardState state)
    {
        ApplyCard(KitStatusBorder, KitStatusText, KitDetailText, state.OpenFingerKit, state.OpenFingerKitDetail);
        // SteamVR 卡片的底色由"驱动是否安装 + SteamVR 是否运行"决定：
        //   已安装 + 运行中 = 绿色；已安装 + 未运行 = 默认深灰
        //   未安装 + 运行中 = 橙色；未安装 + 未运行 = 红色
        ApplyCard(
            SteamVrStatusBorder,
            SteamVrStatusText,
            SteamVrDetailText,
            state.SteamVr,
            state.SteamVrDetail,
            ResolveSteamVrCardTone(state.SteamVrRunning, state.DriverInstalled));
        ApplyCard(DeviceCommStatusBorder, DeviceCommStatusText, DeviceCommDetailText, state.DeviceComm, state.DeviceCommDetail);

        // OpenFingerKit 的独立开关：文案跟随实际进程状态，和 SteamVR 的启动流程无关。
        KitToggleButton.Content = GetOwnerWindow()?.IsBridgeRunning() == true
            ? "停止 OpenFingerKit"
            : "启动 OpenFingerKit";

        _driverInstalled = state.DriverInstalled;
        UpdateDriverButton.Content = state.DriverInstalled ? "卸载驱动" : "安装驱动";
        FriendlyLogTextBox.Text = state.FriendlyLog;
        RawLogTextBox.Text = state.RawLog;
        UpdateControllerStyleEditors(state.ControllerStyle);
    }

    /// <summary>高级面板已改为常显（日志/进程/驱动/报文始终可见），这里保留接口不再隐藏。</summary>
    public void SetProMode(bool enabled)
    {
        if (AdvancedPanel is not null)
        {
            AdvancedPanel.Visibility = Visibility.Visible;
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

    /// <summary>AddCon（手指增量）模式的开关外观。</summary>
    public void SetAddConMode(bool enabled)
    {
        AddConButton.Content = enabled ? "AddCon · 开" : "AddCon";
        AddConButton.ToolTip = enabled
            ? "手指增量模式已开启：只提供手指骨架，不转发手柄按键；点一下恢复桥接"
            : "手指增量模式：只向 SteamVR 提供手指骨架，不转发手柄按键（类似 Shiftall AddCon 的叠加方式）";
    }

    private async void OnToggleAddConClick(object sender, RoutedEventArgs e)
    {
        var owner = GetOwnerWindow();
        if (owner is not null)
        {
            await owner.ToggleAddConModeAsync();
        }
    }

    private async void OnUpdateDriverClick(object sender, RoutedEventArgs e)
    {
        var owner = GetOwnerWindow();
        if (owner is null)
        {
            return;
        }

        // 同一个按钮两个方向：已安装就卸载，没安装就安装。
        if (_driverInstalled)
        {
            await owner.RemoveSteamVrDriverAsync();
        }
        else
        {
            await owner.UpdateSteamVrDriverAsync();
        }
    }

    private static UiTone ResolveSteamVrCardTone(bool steamVrRunning, bool driverInstalled)
    {
        if (driverInstalled)
        {
            return steamVrRunning ? UiTone.Success : UiTone.Neutral;
        }

        return steamVrRunning ? UiTone.Warning : UiTone.Danger;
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

    private static void ApplyCard(
        Border border,
        TextBlock title,
        TextBlock detail,
        StatusBadge badge,
        string detailText,
        UiTone? toneOverride = null)
    {
        var tone = toneOverride ?? badge.Tone;
        border.Background = UiTonePalette.Card(tone);
        border.BorderBrush = UiTonePalette.Edge(tone);
        border.BorderThickness = tone == UiTone.Neutral ? new Thickness(1) : new Thickness(1.25);
        title.Text = badge.Text;
        title.Foreground = UiTonePalette.Text(tone);
        detail.Text = detailText;
    }
}
