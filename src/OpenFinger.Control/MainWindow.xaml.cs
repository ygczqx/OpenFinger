using System.Windows.Controls;

namespace OpenFinger.Control;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        InitializeBackend();
        InitializeShell();
        if (ImuPageView is not null)
        {
            ImuPageView.CalibrationRequested += OnImuCalibrationRequested;
        }

        if (FirmwarePageView is not null)
        {
            FirmwarePageView.ReadPinConfigRequested += OnReadPinConfigRequested;
            FirmwarePageView.FlashFirmwareRequested += OnPanelFlashFirmwareRequested;
            FirmwarePageView.WritePinConfigRequested += OnPanelWritePinConfigRequested;
            FirmwarePageView.ReverifyRequested += OnPanelReverifyRequested;
            FirmwarePageView.ClearLogRequested += OnPanelClearLogRequested;
            FirmwarePageView.PinConfigModeRequested += OnPinConfigModeRequested;
            FirmwarePageView.PortModeSwitchRequested += OnPortModeSwitchRequested;
        }
    }

    private void OnHomeTabClick(object sender, RoutedEventArgs e)
    {
        NavigateToHome();
    }

    private void OnDeviceTabClick(object sender, RoutedEventArgs e)
    {
        NavigateToDevices();
    }

    private void OnFirmwareTabClick(object sender, RoutedEventArgs e)
    {
        NavigateToFirmware();
    }

    private void OnCalibrationTabClick(object sender, RoutedEventArgs e)
    {
        NavigateToCalibration();
    }

    private void OnStatusTabClick(object sender, RoutedEventArgs e)
    {
        NavigateToStatus();
    }

    private void OnLogTabClick(object sender, RoutedEventArgs e)
    {
        NavigateToLog();
    }

    private void OnImuTabClick(object sender, RoutedEventArgs e)
    {
        NavigateToImu();
    }

    public void NavigateToImu()
    {
        ShowPage(ImuPageView, ImuTabButton);
    }

    private void OnPreviewTabClick(object sender, RoutedEventArgs e)
    {
        NavigateToPreview();
    }

    public void NavigateToPreview()
    {
        ShowPage(PreviewPageView, PreviewTabButton);
    }

    private void OnGestureTabClick(object sender, RoutedEventArgs e)
    {
        NavigateToGestures();
    }

    private void OnSettingsTabClick(object sender, RoutedEventArgs e)
    {
        NavigateToSettings();
    }

    private void OnAboutTabClick(object sender, RoutedEventArgs e)
    {
        NavigateToAbout();
    }

    public void NavigateToHome()
    {
        ShowPage(HomePageView, HomeTabButton);
    }

    public void NavigateToDevices()
    {
        ShowPage(DevicesPageView, DeviceTabButton);
    }

    public void NavigateToFirmware(DeviceVm? device = null)
    {
        if (device is not null)
        {
            SelectDevice(device);
        }

        ShowPage(FirmwarePageView, FirmwareTabButton);
    }

    public void NavigateToCalibration()
    {
        ShowPage(CalibrationPageView, CalibrationTabButton);
    }

    public void NavigateToGestures()
    {
        ShowPage(GesturePageView, GestureTabButton);
    }

    public void NavigateToStatus()
    {
        ShowPage(StatusPageView, StatusTabButton);
    }

    public void NavigateToLog()
    {
        ShowPage(LogPageView, LogTabButton);
    }

    public void NavigateToSettings()
    {
        ShowPage(SettingsPageView, SettingsTabButton);
    }

    public void NavigateToAbout()
    {
        ShowPage(AboutPageView, AboutTabButton);
    }

    private void ShowPage(UIElement activePage, Button activeButton)
    {
        HomePageView.Visibility = Visibility.Collapsed;
        DevicesPageView.Visibility = Visibility.Collapsed;
        FirmwarePageView.Visibility = Visibility.Collapsed;
        CalibrationPageView.Visibility = Visibility.Collapsed;
        ImuPageView.Visibility = Visibility.Collapsed;
        PreviewPageView.Visibility = Visibility.Collapsed;
        GesturePageView.Visibility = Visibility.Collapsed;
        StatusPageView.Visibility = Visibility.Collapsed;
        LogPageView.Visibility = Visibility.Collapsed;
        SettingsPageView.Visibility = Visibility.Collapsed;
        AboutPageView.Visibility = Visibility.Collapsed;

        activePage.Visibility = Visibility.Visible;
        ActivateButton(activeButton);
        RememberActivePage(activePage);

        // 预览页：进入即开始采集，离开即停止（不再有「开启预览」按钮）
        PreviewPageView.SetActive(ReferenceEquals(activePage, PreviewPageView));

        RefreshUiFromState();
    }

    private void ActivateButton(Button activeButton)
    {
        HomeTabButton.Style = (Style)FindResource("NavButtonStyle");
        DeviceTabButton.Style = (Style)FindResource("NavButtonStyle");
        FirmwareTabButton.Style = (Style)FindResource("NavButtonStyle");
        CalibrationTabButton.Style = (Style)FindResource("NavButtonStyle");
        ImuTabButton.Style = (Style)FindResource("NavButtonStyle");
        PreviewTabButton.Style = (Style)FindResource("NavButtonStyle");
        GestureTabButton.Style = (Style)FindResource("NavButtonStyle");
        StatusTabButton.Style = (Style)FindResource("NavButtonStyle");
        LogTabButton.Style = (Style)FindResource("NavButtonStyle");
        SettingsTabButton.Style = (Style)FindResource("NavButtonStyle");
        AboutTabButton.Style = (Style)FindResource("NavButtonStyle");
        activeButton.Style = (Style)FindResource("NavButtonActiveStyle");
    }
}
