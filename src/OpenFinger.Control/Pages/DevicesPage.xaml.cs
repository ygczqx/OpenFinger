namespace OpenFinger.Control.Pages;


public partial class DevicesPage : UserControl
{
    public DevicesPage()
    {
        InitializeComponent();
    }

    // 点"历史 ▾"时用最新文件内容重建列表，保证刚保存的 Wi-Fi 立刻可见。
    private void OnWifiHistoryButtonClick(object sender, RoutedEventArgs e)
    {
        var history = OpenFinger.Control.Core.WifiHistoryStore.Load();
        WifiHistoryList.ItemsSource = history
            .Select(entry => new HistoryItem { Ssid = entry.Ssid, Password = entry.Password })
            .ToList();
        WifiHistoryPopup.IsOpen = history.Count > 0;
        if (history.Count == 0)
        {
            WifiHistoryPopup.IsOpen = false;
            return;
        }

        WifiHistoryPopup.IsOpen = true;
    }

    private void OnWifiHistoryItemSelected(object sender, SelectionChangedEventArgs e)
    {
        if (WifiHistoryList.SelectedItem is not HistoryItem item)
        {
            return;
        }

        SsidTextBox.Text = item.Ssid;
        WifiPasswordTextBox.Text = item.Password;
        WifiHistoryPopup.IsOpen = false;
        WifiHistoryList.SelectedItem = null;
    }

    private sealed class HistoryItem
    {
        public string Ssid { get; init; } = string.Empty;

        public string Password { get; init; } = string.Empty;

        public override string ToString() => Ssid;
    }

    private MainWindow? GetOwnerWindow()
    {
        return Window.GetWindow(this) as MainWindow;
    }

    private static DeviceVm? ResolveDevice(object? source)
    {
        return source switch
        {
            FrameworkElement { Tag: DeviceVm device } => device,
            _ => null
        };
    }

    private async void OnRefreshDevicesClick(object sender, RoutedEventArgs e)
    {
        var owner = GetOwnerWindow();
        if (owner is not null)
        {
            await owner.RefreshAllAsync(forceSerialProbe: true);
        }
    }

    private async void OnProvisionClick(object sender, RoutedEventArgs e)
    {
        var owner = GetOwnerWindow();
        if (owner is not null)
        {
            await owner.ProvisionSelectedDeviceAsync(WifiPasswordTextBox.Text);
        }
    }


    private async void OnIdentifyDeviceClick(object sender, RoutedEventArgs e)
    {
        var owner = GetOwnerWindow();
        var device = ResolveDevice(sender);
        if (owner is null || device is null)
        {
            return;
        }

        owner.SelectDevice(device);
        await owner.IdentifySelectedDeviceAsync();
    }

    private async void OnForgetDeviceClick(object sender, RoutedEventArgs e)
    {
        var owner = GetOwnerWindow();
        var device = ResolveDevice(sender);
        if (owner is null || device is null)
        {
            return;
        }

        owner.SelectDevice(device);
        await owner.ForgetSelectedDeviceAsync();
    }

    private void OnOpenFirmwareClick(object sender, RoutedEventArgs e)
    {
        var owner = GetOwnerWindow();
        var device = ResolveDevice(sender);
        if (owner is null || device is null)
        {
            return;
        }

        owner.SelectDevice(device);
        owner.NavigateToFirmware(device);
    }

    private void OnDeviceRoleChanged(object sender, SelectionChangedEventArgs e)
    {
        var owner = GetOwnerWindow();
        if (owner is null || sender is not ComboBox comboBox)
        {
            return;
        }

        // 保留"不依赖键盘焦点/下拉展开"的行为：鼠标点选时焦点会跑到弹层上，
        // 用旧的焦点守卫会让"选了新角色却从没保存过"。
        var device = ResolveDevice(sender);
        if (device is null)
        {
            return;
        }

        var selectedRole = comboBox.SelectedValue as string ?? string.Empty;
        MainWindow.DebugLog("role", $"OnDeviceRoleChanged: comboBox.SelectedValue={selectedRole}, device={device.DisplayName}, device.Role={device.Role}");

        // 值没变就是刷新时控件补发的事件，不是用户操作：不提交，只在过程记录里留一行。
        if (string.Equals(selectedRole, device.Role, StringComparison.OrdinalIgnoreCase))
        {
            MainWindow.DebugLog("role", "  角色未变化，跳过提交（刷新回写导致的事件）");
            owner.AppendFriendlyFirmwareLine("提交引脚配置与设备配置相同。");
            return;
        }

        owner.NotifyRoleEdited(device);
    }
}
