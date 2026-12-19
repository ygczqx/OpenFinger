using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace OpenFinger.Control;

public partial class MainWindow
{
    private const int FingerTestRuntimePort = 39004;
    private static readonly TimeSpan DeviceRefreshInterval = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan PortAgeRefreshInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan RuntimeUiRefreshInterval = TimeSpan.FromMilliseconds(33);
    private static readonly TimeSpan SerialProbeInterval = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan SerialStatusCacheTtl = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RuntimePresentFreshFor = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan RuntimeStaleAfter = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan TrackingDisableGrace = TimeSpan.FromMilliseconds(180);
    private static readonly TimeSpan RawLogUiUpdateInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan DashboardUiRefreshInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan RecentRuntimeForSerialSkip = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan WifiReachabilityCacheTtl = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan DeviceHeartbeatFreshFor = TimeSpan.FromSeconds(4);

    // 改完佩戴方式后等设备确认的时间。设备心跳 1 秒一次、串口探测 20 秒一次，
    // 12 秒足够覆盖串口探测那一档，又不会让 UI 长时间停在"待确认"。
    private const int PendingRoleConfirmTimeoutSeconds = 12;
    private static readonly TimeSpan ProcessStatusRefreshInterval = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan PortInventoryCacheTtl = TimeSpan.FromMilliseconds(1200);
    private static readonly TimeSpan FirmwarePortReadyTimeout = TimeSpan.FromSeconds(18);
    private static readonly TimeSpan FullDeviceRefreshWhileRuntimeActive = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan VisiblePageRefreshWhileRuntimeActive = TimeSpan.FromSeconds(1);
    private const int MaxServiceLogLines = 160;
    private const int MaxRuntimeLogLines = 120;
    private static readonly string[] FingerNames = ["thumb", "index", "middle", "ring", "pinky"];
    private static readonly StatusVisual OfflineVisual = new(CreateBrush("#94A3B8"), CreateBrush("#F1F5F9"), CreateBrush("#64748B"));
    private static readonly StatusVisual ConnectedVisual = new(CreateBrush("#3B82F6"), CreateBrush("#EFF6FF"), CreateBrush("#2563EB"));
    private static readonly StatusVisual SuccessVisual = new(CreateBrush("#10B981"), CreateBrush("#ECFDF5"), CreateBrush("#059669"));
    private static readonly StatusVisual WarningVisual = new(CreateBrush("#F59E0B"), CreateBrush("#FFFBEB"), CreateBrush("#D97706"));
    private static readonly StatusVisual DangerVisual = new(CreateBrush("#EF4444"), CreateBrush("#FEF2F2"), CreateBrush("#DC2626"));

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern int SendARP(int destIp, int srcIp, byte[] macAddr, ref int phyAddrLen);

    private sealed class RuntimeSideCache
    {
        public DateTime LastSeenUtc { get; set; } = DateTime.MinValue;
        public bool TrackingEnabled { get; set; } = true;
        public DateTime TrackingDisabledSinceUtc { get; set; } = DateTime.MinValue;
        public int[] Raws { get; } = new int[5];
        public bool[] PacketActive { get; } = new bool[5];
        public double[] FilteredBends { get; } = new double[5];
        public bool[] FilterInitialized { get; } = new bool[5];
        public int JoystickRawX { get; set; } = -1;
        public int JoystickRawY { get; set; } = -1;
        public bool? JoystickPressed { get; set; }
    }

    private sealed class StatusVisual
    {
        public StatusVisual(Brush accent, Brush background, Brush text)
        {
            Accent = accent;
            Background = background;
            Text = text;
        }

        public Brush Accent { get; }
        public Brush Background { get; }
        public Brush Text { get; }
    }

    private sealed class DeviceHeartbeatSnapshot
    {
        public required string SourceIp { get; init; }
        public required SerialStatusDto Status { get; init; }
        public required DateTime SeenUtc { get; init; }
    }

    private sealed class SerialProbeResult
    {
        public required string Port { get; init; }
        public SerialStatusDto? Status { get; init; }
        public string? ErrorMessage { get; init; }
    }

    private sealed class ReachabilityProbeResult
    {
        public required string Ip { get; init; }
        public required bool Reachable { get; init; }
        public required DateTime SeenUtc { get; init; }
    }

    private sealed class ProcessStatusSnapshot
    {
        public bool SteamVrRunning { get; init; }
        public bool VrServerRunning { get; init; }
        public bool BridgeRunning { get; init; }
        public bool LegacyServiceRunning { get; init; }
    }

    private sealed class SteamVrDriverSnapshot
    {
        public bool RuntimeDetected { get; init; }
        public bool ToolAvailable { get; init; }
        public bool FilesReady { get; init; }
        public bool Registered { get; init; }
        public bool IsLatest { get; init; }
        public bool HasMultipleRegistrations { get; init; }
        public string RuntimePath { get; init; } = string.Empty;
        public string ConfigPath { get; init; } = string.Empty;
        public string ToolPath { get; init; } = string.Empty;
        public string ExpectedDriverPath { get; init; } = string.Empty;
        public string RegisteredDriverPath { get; init; } = string.Empty;
        public IReadOnlyList<string> RegisteredPaths { get; init; } = Array.Empty<string>();
        public string CurrentBuildText { get; init; } = "--";
        public string InstalledBuildText { get; init; } = "--";
    }

    private readonly MainVm _vm = new();
    private readonly OpenFingerConfigStore _configStore = new();
    private readonly FirmwareTools _firmwareTools = new(FirmwareTools.ResolveRepositoryRoot());
    private readonly DispatcherTimer _refreshTimer = new(DispatcherPriority.Background) { Interval = DeviceRefreshInterval };
    private readonly DispatcherTimer _portAgeTimer = new(DispatcherPriority.Background) { Interval = PortAgeRefreshInterval };
    // 运行时帧必须按固定节奏发出去：Background 优先级在界面忙时会被推迟，
    // 导致手势按键和骨架更新一起变慢，所以用 Normal。
    private readonly DispatcherTimer _runtimeUiTimer = new(DispatcherPriority.Normal) { Interval = RuntimeUiRefreshInterval };
    private readonly ConcurrentQueue<string> _runtimeLines = new();
    private readonly Dictionary<string, DateTime> _udpSeenByIp = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _runtimeSeenBySide = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _trackingEnabledBySide = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _trackingDisabledSinceBySide = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SerialStatusDto> _serialStatusByPort = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _serialStatusSeenByPort = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _wifiReachableByIp = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _wifiReachableSeenByIp = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DeviceHeartbeatSnapshot> _heartbeatByDeviceKey = new(StringComparer.OrdinalIgnoreCase);

    // 用户刚改过"佩戴方式"之后的等待确认窗口。
    // 角色是走 Wi-Fi UDP 下发的，设备要下一个心跳/串口探测才会回报新值；而设备列表每 3 秒
    // 用"设备上报角色优先"的规则重建一次，缓存里的串口状态最长 60 秒有效。没有这个窗口时：
    // 用户选右手 -> 下一次刷新用缓存里的旧角色把下拉框改回左手 -> 绑定变化又触发
    // SelectionChanged -> 把"左手"当成用户的修改再写给设备 -> 真的被改回去。
    private string _pendingRoleDeviceId = string.Empty;
    private string _pendingRoleValue = string.Empty;
    private DateTime _pendingRoleUntilUtc = DateTime.MinValue;
    private readonly Dictionary<string, DateTime> _firmwarePortArrivedUtc = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _knownFirmwarePorts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _serviceLogLines = new();
    private readonly object _runtimeCacheLock = new();
    private readonly object _latestRuntimePacketLock = new();
    private readonly SemaphoreSlim _portInventoryLock = new(1, 1);
    private readonly Dictionary<string, RuntimeSideCache> _runtimeCacheBySide = new(StringComparer.OrdinalIgnoreCase)
    {
        ["left"] = new(),
        ["right"] = new()
    };

    private OpenFingerAppConfig _config = new();
    private UdpRuntimeMonitor? _udpMonitor;

    // 最近一帧 IMU（毫秒 + 加速度 mg + 角速度 0.001°/s）
    private readonly object _imuLock = new();
    private DateTime _imuUpdatedUtc = DateTime.MinValue;
    private int _imuAx, _imuAy, _imuAz, _imuGx, _imuGy, _imuGz;

    // 最近一帧姿态四元数（6 路：手背 + 五指）
    private readonly object _quatLock = new();
    private readonly DateTime[] _quatUpdatedUtc = new DateTime[6];
    private readonly double[] _quatW = { 1, 1, 1, 1, 1, 1 };
    private readonly double[] _quatX = new double[6];
    private readonly double[] _quatY = new double[6];
    private readonly double[] _quatZ = new double[6];
    private readonly bool[] _quatSeen = new bool[6];
    // OFQ v9/v10 附带的映射后、已减零偏角速度（rad/s）与加速度（g）
    private readonly double[] _quatGx = new double[6];
    private readonly double[] _quatGy = new double[6];
    private readonly double[] _quatGz = new double[6];
    private readonly double[] _quatAx = new double[6];
    private readonly double[] _quatAy = new double[6];
    private readonly double[] _quatAz = new double[6];
    private readonly double[] _quatAccMag = new double[6];
    private readonly bool[] _quatGyroValid = new bool[6];
    private readonly bool[] _quatAccValid = new bool[6];

    // v10：陀螺仪轴投影积分 + 加速度重力倾斜校正状态（UDP 线程写、UI/校准线程读，统一 _imuGyroLock）
    //   bendDeg  = ∫(ω_f·(R_mᵀn) - ω_h·n)dt   ，弯曲角（度，握拳方向为正）
    //   splayDeg = ∫(ω_f·(R_mᵀm) - ω_h·m)dt   ，张开角（度）
    //   tiltDeg  = 两颗加速度计重力方向绕弯曲轴的相对倾斜角（绝对参考，用于初始化和慢速校正）
    private readonly double[] _imuBendDeg = new double[5];
    private readonly double[] _imuSplayDeg = new double[5];
    private readonly double[] _imuTiltDeg = new double[5];
    private readonly double[] _imuSplayTiltDeg = new double[5];
    private readonly bool[] _imuGyroAngleValid = new bool[5];

    /// <summary>每指 v10 运行时使用的固定标定参数（由校准存档生成，整体替换保证线程安全）。</summary>
    private sealed class ImuAxisRuntimeConfig
    {
        public System.Windows.Media.Media3D.Quaternion Mount;
        public System.Windows.Media.Media3D.Vector3D BendAxisHand;
        public System.Windows.Media.Media3D.Vector3D BendAxisFinger;
        public bool HasSplay;
        public System.Windows.Media.Media3D.Vector3D SplayAxisHand;
        public System.Windows.Media.Media3D.Vector3D SplayAxisFinger;
        public double TiltZeroDeg;
        public double SplayTiltZeroDeg;
    }

    private ImuAxisRuntimeConfig?[] _imuAxisRuntimeConfig = new ImuAxisRuntimeConfig?[5];

    // 方案 2：陀螺差分相对姿态积分状态（UDP 线程写、UI/校准线程读，统一用 _imuGyroLock）
    private readonly object _imuGyroLock = new();
    private readonly System.Windows.Media.Media3D.Quaternion[] _imuRelGyro = new System.Windows.Media.Media3D.Quaternion[5];
    private readonly bool[] _imuRelGyroValid = new bool[5];
    private readonly double[] _imuFusionStillSec = new double[5];
    private readonly DateTime[] _imuFusionLastUtc = new DateTime[5];
    private bool _imuGyroPrevFrameValid;
    private uint _imuGyroPrevMillis;
    private uint _imuGyroPrevSeq;
    private readonly System.Windows.Media.Media3D.Quaternion[] _imuGyroPrevQuat = new System.Windows.Media.Media3D.Quaternion[6];
    private readonly bool[] _imuGyroPrevQuatValid = new bool[6];
    private readonly double[] _imuGyroPrevGx = new double[6];
    private readonly double[] _imuGyroPrevGy = new double[6];
    private readonly double[] _imuGyroPrevGz = new double[6];
    private readonly bool[] _imuGyroPrevValid = new bool[6];
    private int _imuSensorCount;
    // IMU 张开角（-1..1）与漂移抑制基线（按手指）
    private readonly double[] _imuSplay = new double[5];
    // IMU 弯曲度（0=伸直, 1=握紧），直接作为驱动的 bend
    private readonly double[] _imuCurl = new double[5];
    // 诊断用：每根手指当前的 raw 弯曲角（度），显示在 IMU 页的「弯曲诊断」表格
    private readonly double[] _imuCurlRawDeg = new double[5];
    // curl 基线（IMU 安装角度带来的固定偏移），连上后前若干帧自动标定
    private readonly double[] _imuCurlBaseline = new double[5];
    private readonly int[] _imuCurlBaselineSamples = new int[5];
    private readonly double[] _imuSplayBaseline = new double[5];
    private readonly bool[] _imuSplayBaselineReady = new bool[5];
    // 自适应量程：每根手指实际能达到的最大弯曲角（度）。
    // 校准里的 FistDeg 只能当种子，测量误差大时会明显偏小或偏大，
    // 所以运行时按实测峰值的缓慢衰减来自适应，保证 0→1 能走满整个行程。
    private readonly double[] _imuCurlRangeDeg = new double[5];
    private readonly DateTime[] _imuCurlRangeUtc = new DateTime[5];
    // 静止检测：手指不动时快速把基线拉回，抑制无磁力计的 yaw 漂移
    private readonly double[] _imuStillSeconds = new double[5];
    private readonly System.Windows.Media.Media3D.Quaternion[] _imuLastQuat = new System.Windows.Media.Media3D.Quaternion[5];
    private readonly DateTime[] _imuLastQuatUtc = new DateTime[5];
    // 每指在线估计的 6 轴 IMU「世界 yaw 偏置」补偿：
    //   rel = conj(hand) ⊗ Rz(ψ) ⊗ finger
    // 两颗没有磁力计的 IMU 各自世界 yaw 基准不同，Rz(ψ) 把手指 IMU 的世界 yaw
    // 对到手背 IMU 的世界系上。ψ 由「刚体同步转动时两者世界增量旋转轴只差绕 Z 的 yaw」
    // 在线解出，只依赖帧间变化，不依赖手指是否真的笔直。
    private readonly double[] _imuYawOffsetRad = new double[5];
    private readonly double[] _imuYawAccCos = new double[5];
    private readonly double[] _imuYawAccSin = new double[5];
    private readonly System.Windows.Media.Media3D.Quaternion[] _imuYawPrevHand = new System.Windows.Media.Media3D.Quaternion[5];
    private readonly System.Windows.Media.Media3D.Quaternion[] _imuYawPrevFinger = new System.Windows.Media.Media3D.Quaternion[5];
    private readonly bool[] _imuYawPrevValid = new bool[5];
    private readonly bool[] _imuYawPrevHandFromController = new bool[5];
    private readonly DateTime[] _imuYawPrevUtc = new DateTime[5];
    private bool _imuYawCalibrationDirty;
    private DateTime _imuYawCalibrationSaveUtc = DateTime.MinValue;
    // 输出平滑（IMU 的 pitch/yaw 噪声很直接，不平滑会在 Home 里抖成一片）
    private readonly double[] _imuCurlSmoothed = new double[5];
    private readonly double[] _imuSplaySmoothed = new double[5];
    private bool _imuSmoothPrimed;
    private DateTime _imuSmoothUtc = DateTime.MinValue;
    private DateTime _imuFrameUtc = DateTime.MinValue;
    private RuntimeFramePublisher? _runtimePublisher;
    private RuntimeFramePublisher? _fingerTestPublisher;
    private bool _firmwareBusy;
    private bool _refreshDevicesBusy;
    private bool _deviceActionBusy;
    private bool _suppressFingerConfigSave;
    private bool _suppressSelectedDeviceEvents;
    private bool _suppressFirmwareReportRateEvents;
    private bool _suspendFirmwareSelectionSync;
    /// <summary>防止 RebuildVisibleFirmwarePackages 因回写 FirmwareTarget 而重入。</summary>
    private bool _rebuildingVisiblePackages;
    private bool _firmwarePortsInitialized;
    private int _runtimeUiDirty;
    private DateTime _statusLinePinnedUntilUtc = DateTime.MinValue;
    private DateTime _lastSerialProbeUtc = DateTime.MinValue;
    private DateTime _lastRawLogUiUpdateUtc = DateTime.MinValue;
    private DateTime _lastDashboardUiRefreshUtc = DateTime.MinValue;
    private DateTime _lastProcessStatusRefreshUtc = DateTime.MinValue;
    private DateTime _lastPortInventoryRefreshUtc = DateTime.MinValue;
    private DateTime _lastFullDeviceRefreshUtc = DateTime.MinValue;
    private DateTime _latestRuntimePacketUtc = DateTime.MinValue;
    private string _lastFirmwareSelectionDeviceId = string.Empty;

    /// <summary>
    /// 最近一次通过 verify/刷写确认到的固件信息（版本 / 板型 / 频率）和它对应的串口。
    /// RefreshDevicesAsync 每次都会用设备对象里的旧值覆盖检测结果，
    /// 导致"验证显示 POT 0.3.5，几秒后又变回 IMU 0.2.2"。这里缓存已确认的值，
    /// 覆盖时优先用它；设备真的换了固件（verify 又跑一次）才会更新。
    /// </summary>
    private string _verifiedFirmwarePort = string.Empty;
    private string _verifiedFirmwareVersion = string.Empty;
    private string _verifiedFirmwareTarget = string.Empty;
    private string _verifiedFirmwareReportHz = string.Empty;
    private string _lastAppliedFirmwareDefaultsPackageId = string.Empty;
    private string _lastAppliedFirmwareDefaultsTarget = string.Empty;
    private string _latestRuntimeSourceIp = string.Empty;
    private string _latestRuntimeSide = "right";
    private int _latestRuntimeMask;
    private bool? _latestRuntimeTrackingEnabled;
    private int? _latestRuntimeJoystickRawX;
    private int? _latestRuntimeJoystickRawY;
    private bool? _latestRuntimeJoystickPressed;
    private bool _firmwareReportRateUserOverride;
    private IReadOnlyList<string> _cachedAvailablePorts = Array.Empty<string>();
    private SteamVrDriverSnapshot _steamVrDriverSnapshot = new();

    private void InitializeBackend()
    {
        DataContext = _vm;
        _config = _configStore.Load();
        LoadControllerStylesFromSharedConfig();
        ThemeManager.ApplyThemeMode(_config.Ui.ThemeMode);

        foreach (var finger in FingerNames)
        {
            _vm.LeftFingers.Add(new FingerRuntimeVm { Name = finger, DisplayName = GetFingerDisplayName(finger) });
            _vm.RightFingers.Add(new FingerRuntimeVm { Name = finger, DisplayName = GetFingerDisplayName(finger) });
        }

        AttachFingerHandlers("left", _vm.LeftFingers);
        AttachFingerHandlers("right", _vm.RightFingers);
        ApplyFingerConfigState();
        CalibrationPageView.ApplyAlgorithmTuning(_config.AlgorithmTuning);
        CalibrationPageView.ApplyJoystickSettings(_config.Joystick);
        CalibrationPageView.ApplyPoseOffsets(_config.PoseOffsets);

        foreach (var option in FirmwareTargetCatalog.TargetOptions)
        {
            _vm.FirmwareTargetOptions.Add(option);
        }

        foreach (var option in FirmwareTargetCatalog.ReportRateOptions)
        {
            _vm.FirmwareReportRateOptions.Add(option);
        }

        // IMU 固件支持的采样频率：30 Hz 最省电、发热最低，50/100 逐步升高
        foreach (var hz in new[] { 30, 50, 100 })
        {
            _vm.FirmwareImuHzOptions.Add(new FirmwareModeOption { Value = hz.ToString(), Label = $"{hz} Hz" });
        }

        foreach (var option in Esp32C3PinCatalog.TrackingSwitchModes)
        {
            _vm.FirmwareTrackingSwitchModes.Add(option);
        }

        LoadFirmwareSettingsIntoVm();
        _vm.PropertyChanged += ViewModel_PropertyChanged;
        _refreshTimer.Tick += async (_, _) => await RefreshDevicesAsync();

        // USB 数据订阅只挂一次（以前挂在 StartUdpMonitor 里，UDP 重启会重复订阅，一帧被处理多次）
        _usbRuntimeReader.LineReceived += OnUsbRuntimeLine;

        // 启动时就把内置的 espflash 解包好（用户只拷 exe / 杀软删了 FirmwareTools 也能刷写）
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                Core.BundledEspflash.EnsureAvailable();
            }
            catch
            {
            }
        });
        _portAgeTimer.Tick += (_, _) => RefreshFirmwarePortAgeLabels();
        _runtimeUiTimer.Tick += (_, _) => FlushRuntimeUi();

        Loaded += MainWindow_Loaded;
        Closed += MainWindow_Closed;

        SyncUdpMonitorMode();
        SetProMode(_config.Ui.ProMode);
        RefreshUiFromState();
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _ = BeginStartupIntroAsync();

        if (StopServiceIfRunning(out var stopMessage) && !string.IsNullOrWhiteSpace(stopMessage))
        {
            AppendLog(stopMessage);
            SetPinnedStatusLine(stopMessage, 5);
        }

        await RefreshFirmwareCatalogAsync();
        await RefreshPortsAsync();
        await RefreshDevicesAsync(forceSerialProbe: true);
        _refreshTimer.Start();
        _portAgeTimer.Start();
        _runtimeUiTimer.Start();
        CompleteShellStartup();
        if (_config.Ui.Updates.CheckOnStartup)
        {
            _ = CheckForUpdatesAsync(userInitiated: false);
        }
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        _refreshTimer.Stop();
        _portAgeTimer.Stop();
        _runtimeUiTimer.Stop();
        StopUdpMonitor();
        StopRuntimePublisher();
        StopFingerTestPublisher();
        DisposeTrayIcon();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= SystemEvents_UserPreferenceChanged;

        // 必须显式退出 OpenVR 会话：否则 vrserver 可能残留，
        // Steam 会一直显示「SteamVR 正在运行」却找不到窗口。
        try
        {
            _vrControllerReader?.Dispose();
        }
        catch
        {
        }

        _vrControllerReader = null;
    }

    private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainVm.SelectedDevice))
        {
            if (_suppressSelectedDeviceEvents)
            {
                return;
            }

            ApplySelectedDeviceState();
            RefreshUiFromState();
            return;
        }

        if (e.PropertyName == nameof(MainVm.FirmwarePort))
        {
            // 用户在下拉底部选了「手动选择 / 自动选择」：切换模式并重建列表，不把它当成真实串口
            if (string.Equals(_vm.FirmwarePort, PortModeSwitchValue, StringComparison.Ordinal))
            {
                ToggleFirmwarePortShowAll();
            }

            return;
        }

        if (e.PropertyName == nameof(MainVm.FirmwareTarget))
        {
            _firmwareReportRateUserOverride = false;
            RefreshFirmwareTargetOptions(normalizeSelection: true);
            // 先按新板型筛选可选包，再应用默认值，避免把旧板型的包默认值套进来
            RebuildVisibleFirmwarePackages();
            ApplyPackageSelectionDefaults(forcePackageDefaults: true, forceReportRate: true);

            // 引脚下拉的候选项刚按新板型重建过，必须让面板用新集合重新绑定，
            // 否则切到 C3 后下拉里还是 S3 的 GPIO1~13。
            _firmwarePinPanelsInitialized = false;
            SyncFirmwarePinConfigPanels();

            RefreshUiFromState();
            return;
        }

        if (e.PropertyName == nameof(MainVm.FirmwareReportRateHz))
        {
            if (!_suppressFirmwareReportRateEvents)
            {
                _firmwareReportRateUserOverride = true;
            }

            _config.Firmware.ReportRateHz = Math.Clamp(_vm.FirmwareReportRateHz, 10, 240);
            _configStore.Save(_config);
            RefreshUiFromState();
            return;
        }
    }

    public async Task RefreshAllAsync(bool forceSerialProbe = false)
    {
        await RefreshDevicesAsync(forceSerialProbe: forceSerialProbe);
        await RefreshPortsAsync();
    }

    public async Task RefreshFirmwarePortsOnlyAsync()
    {
        await RefreshPortsAsync();
        RefreshUiFromState();
    }

    public void SelectDevice(DeviceVm? device)
    {
        _vm.SelectedDevice = device;
    }

    /// <summary>把震动强度/时长通过 UDP 下发给设备（存进设备 NVS）。</summary>
    public void ApplyHapticSettings(int duty, int pulseMs, bool testBuzz = false)
    {
        var device = _vm.SelectedDevice
            ?? _vm.Devices.FirstOrDefault(item => !string.IsNullOrWhiteSpace(item.StaIp));

        if (device is null)
        {
            SetPinnedStatusLine("没有可用的设备，无法下发震动设置。", 6);
            return;
        }

        var cmd = $"OFADC_CFG haptic_duty={duty}&haptic_pulse_ms={pulseMs}";
        if (testBuzz)
        {
            cmd += "&haptic_test=1";
        }

        SendUdpConfig(device, cmd, out var reason);
        SetPinnedStatusLine(string.IsNullOrEmpty(reason)
            ? $"震动设置已下发：强度 {duty} / 时长 {pulseMs}ms"
            : $"震动设置下发失败：{reason}", 6);
    }

    public void NotifyRoleEdited(DeviceVm? device)
    {
        if (device is null)
        {
            return;
        }

        var normalizedRole = NormalizeRoleForUi(device.Role, _vm.Role);
        if (!string.Equals(device.Role, normalizedRole, StringComparison.OrdinalIgnoreCase))
        {
            device.Role = normalizedRole;
        }

        if (_vm.SelectedDevice?.Id == device.Id)
        {
            _vm.Role = normalizedRole;
        }

        DebugLog("role", $"NotifyRoleEdited: device={device.DisplayName}, 输入 role={device.Role}, 归一化={normalizedRole}, StaIp={device.StaIp}");

        // 记下"用户刚选的角色"，接下来的刷新窗口里不允许被设备/缓存上报的旧值覆盖。
        _pendingRoleDeviceId = device.Id;
        _pendingRoleValue = normalizedRole;
        _pendingRoleUntilUtc = DateTime.UtcNow.AddSeconds(PendingRoleConfirmTimeoutSeconds);
        // 串口状态缓存和心跳缓存里可能还是改动前的角色，先作废，避免下一次刷新立刻把 UI 改回去。
        InvalidateCachedRoleEvidence(device);

        // 先把角色发给设备（UDP，不需要 USB）——不能依赖下面的持久化结果，
        // 否则 PersistDeviceRole 一旦返回 false 就整段跳过，设备永远收不到命令。
        var sentOverUdp = SendUdpConfig(device, $"OFADC_CFG role={normalizedRole}", out var udpFailure);

        var persisted = PersistDeviceRole(device, normalizedRole);
        DebugLog("role", $"  PersistDeviceRole={persisted}");
        if (persisted)
        {
            _configStore.Save(_config);
            DebugLog("role", "  config saved");
        }

        var roleText = normalizedRole == "left" ? "左手" : "右手";
        if (!sentOverUdp)
        {
            var reason = string.IsNullOrWhiteSpace(udpFailure) ? "命令没有送到设备" : udpFailure;
            SetPinnedStatusLine(
                $"已把 {device.DisplayName} 记为{roleText}，但{reason}。"
                + "请确认设备在线（或用 USB 写入配置）。",
                8);
        }
        else if (!device.Online)
        {
            // IP 是历史记录里的，设备可能早就掉线了：命令发出去了，但大概率没人接收。
            SetPinnedStatusLine(
                $"已把 {device.DisplayName} 记为{roleText}，但设备当前不在线（没有心跳/实时数据），"
                + "角色很可能没有生效。等设备重新上线后请确认一次。",
                8);
        }
        else
        {
            SetPinnedStatusLine($"已将 {device.DisplayName} 设置为{roleText}，正在等待设备确认。", 4);
        }
    }

    /// <summary>
    /// 把某个设备的串口状态缓存和心跳缓存作废。
    /// 角色刚被修改时，这两份缓存里通常还是旧角色，而刷新逻辑是"设备上报优先"。
    /// </summary>
    private void InvalidateCachedRoleEvidence(DeviceVm device)
    {
        if (!string.IsNullOrWhiteSpace(device.SerialPort))
        {
            _serialStatusByPort.Remove(device.SerialPort);
            _serialStatusSeenByPort.Remove(device.SerialPort);
        }

        foreach (var key in _heartbeatByDeviceKey.Keys.ToList())
        {
            var snapshot = _heartbeatByDeviceKey[key];
            var sameMac = !string.IsNullOrWhiteSpace(device.Mac)
                && string.Equals(snapshot.Status.Mac, device.Mac, StringComparison.OrdinalIgnoreCase);
            var sameName = !string.IsNullOrWhiteSpace(device.DisplayName)
                && string.Equals(snapshot.Status.Device, device.DisplayName, StringComparison.OrdinalIgnoreCase);
            var sameIp = !string.IsNullOrWhiteSpace(device.StaIp)
                && (string.Equals(snapshot.SourceIp, device.StaIp, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(NormalizeStaIp(snapshot.Status.StaIp), NormalizeStaIp(device.StaIp), StringComparison.OrdinalIgnoreCase));
            if (sameMac || sameName || sameIp)
            {
                _heartbeatByDeviceKey.Remove(key);
            }
        }
    }

    /// <summary>
    /// 刷新出来的设备快照里，如果角色还是旧值，但用户刚改过并且设备还没确认，
    /// 就用用户选的值，避免下拉框被刷新改回去（改回去还会再触发一次提交）。
    /// </summary>
    private void ApplyPendingRoleOverride(IReadOnlyList<DeviceVm> snapshots)
    {
        if (string.IsNullOrWhiteSpace(_pendingRoleDeviceId))
        {
            return;
        }

        if (_pendingRoleUntilUtc <= DateTime.UtcNow)
        {
            ClearPendingRoleOverride();
            return;
        }

        foreach (var snapshot in snapshots)
        {
            if (!string.Equals(snapshot.Id, _pendingRoleDeviceId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.Equals(snapshot.Role, _pendingRoleValue, StringComparison.OrdinalIgnoreCase))
            {
                // 设备已经回报了新角色，确认完成，窗口可以关掉。
                ClearPendingRoleOverride();
                return;
            }

            DebugLog("role", $"  刷新时保持了待确认角色 {_pendingRoleValue}（设备上报仍是 {snapshot.Role}）");
            snapshot.Role = _pendingRoleValue;
            return;
        }
    }

    private void ClearPendingRoleOverride()
    {
        _pendingRoleDeviceId = string.Empty;
        _pendingRoleValue = string.Empty;
        _pendingRoleUntilUtc = DateTime.MinValue;
    }

    public async Task StartSteamVrAsync()
    {
        try
        {
            // 这个按钮只负责启动 SteamVR。
            // OpenFingerKit（controller bridge）是独立组件，由状态页手动启停；
            // 需要随 GUI 自动启动时，用设置页的开关单独控制。
            Process.Start(new ProcessStartInfo
            {
                FileName = "steam://run/250820",
                UseShellExecute = true
            });
            SetPinnedStatusLine("已请求启动 SteamVR。", 5);
            await Task.Delay(1200);
            UpdateProcessStatus();
            RefreshUiFromState();
        }
        catch (Exception ex)
        {
            SetPinnedStatusLine($"启动 SteamVR 失败: {ex.Message}");
        }
    }

    public async Task RestartSteamVrAsync()
    {
        try
        {
            StopSteamVrProcesses();
            SetPinnedStatusLine("正在重启 SteamVR...", 4);
            await Task.Delay(1200);
            UpdateProcessStatus();
            RefreshUiFromState();
            await StartSteamVrAsync();
        }
        catch (Exception ex)
        {
            SetPinnedStatusLine($"重启 SteamVR 失败: {ex.Message}", 8);
        }
    }

    private bool? _claimHandRole;

    /// <summary>
    /// 共享配置（openfinger_config.json）里 steamvr.claim_hand_role 的当前值。
    /// true = 手套模式（OpenFinger 虚拟手占用手部角色、驱动手指）；
    /// false = 手柄模式（角色归真实控制器，按键/摇杆原生可用）。
    /// </summary>
    private bool ClaimHandRole => _claimHandRole ??= ReadClaimHandRole();

    private static bool ReadClaimHandRole()
    {
        try
        {
            if (File.Exists(SharedCoreConfigPath))
            {
                var root = JsonNode.Parse(File.ReadAllText(SharedCoreConfigPath))?.AsObject();
                if (root?["steamvr"] is JsonObject steamVr
                    && steamVr["claim_hand_role"] is JsonValue value
                    && value.TryGetValue<bool>(out var enabled))
                {
                    return enabled;
                }
            }
        }
        catch
        {
            // 读不到就按默认值处理：驱动默认也是 true（手套模式）。
        }

        return true;
    }

    private static void WriteClaimHandRole(bool claimHandRole)
    {
        JsonObject root;
        try
        {
            root = File.Exists(SharedCoreConfigPath)
                ? JsonNode.Parse(File.ReadAllText(SharedCoreConfigPath))?.AsObject() ?? new JsonObject()
                : new JsonObject();
        }
        catch
        {
            root = new JsonObject();
        }

        var steamVr = root["steamvr"] as JsonObject ?? new JsonObject();
        root["steamvr"] = steamVr;
        steamVr["claim_hand_role"] = claimHandRole;

        Directory.CreateDirectory(Path.GetDirectoryName(SharedCoreConfigPath)!);
        File.WriteAllText(
            SharedCoreConfigPath,
            root.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>
    /// 顶部「当前控制器」按钮：文案 + 配色。
    /// 手套 = 绿色（OpenFinger 驱动手指），手柄 = 橙黄色（角色交还真实控制器）。
    /// </summary>
    private void UpdateCompactHandRoleButton()
    {
        var isGlove = ClaimHandRole;
        CompactHandRoleButton.Content = isGlove ? "手套" : "手柄";
        CompactHandRoleButton.Background = (Brush)FindResource(isGlove ? "BrushSuccessBg" : "BrushWarningBg");
        CompactHandRoleButton.Foreground = (Brush)FindResource(isGlove ? "BrushSuccessText" : "BrushWarningText");
        CompactHandRoleButton.BorderBrush = (Brush)FindResource(isGlove ? "BrushSuccessBorder" : "BrushWarningBorder");
    }

    /// <summary>
    /// 状态页的「手柄 / 手套」切换。驱动只在启动时读配置，所以切换后需要重启 SteamVR 才生效。
    /// </summary>
    public async Task ToggleHandRoleModeAsync()
    {
        try
        {
            var next = !ClaimHandRole;
            WriteClaimHandRole(next);
            _claimHandRole = next;
            StatusPageView.SetHandRoleMode(next);
            UpdateCompactHandRoleButton();

            var note = next
                ? "已切换为「手套」：由 OpenFinger 驱动手指，真实手柄的按键/摇杆将不可用。"
                : "已切换为「手柄」：手部角色交还真实控制器，按键/摇杆原生可用。";

            // 驱动每 0.5 秒热加载一次配置，所以"驱动收到意图"是瞬间的（日志里同一毫秒就能看到）；
            // 但 SteamVR / PICO 真正重新分配左右手角色有它自己的节奏，实测通常要等十几秒，
            // 这段时间不受我们控制，因此如实提示，避免误以为没生效。
            if (Process.GetProcessesByName("vrserver").Length == 0)
            {
                SetPinnedStatusLine(note + " SteamVR 未运行，下次启动时自动生效。", 10);
            }
            else
            {
                SetPinnedStatusLine(note + " 驱动已立即收到；SteamVR 真正完成角色切换通常需要 10–30 秒。", 12);
            }

            RefreshUiFromState();
        }
        catch (Exception ex)
        {
            SetPinnedStatusLine($"切换手柄/手套模式失败: {ex.Message}", 8);
        }
    }

    public async Task StartBridgeAsync()
    {
        try
        {
            // 手动启动 OpenFingerKit 才打开控制器按键转发，和"启动 SteamVR"彻底解耦。
            var notes = new List<string>();
            if (TrySetSteamVrForwardControllerInputs(true, out var forwardMessage)
                && !string.IsNullOrWhiteSpace(forwardMessage))
            {
                notes.Add(forwardMessage);
            }

            if (!EnsureBridgeRunning(out var message))
            {
                SetPinnedStatusLine(message);
                return;
            }

            notes.Add(string.IsNullOrWhiteSpace(message) ? "bridge 已在运行。" : message);
            SetPinnedStatusLine(string.Join(" ", notes), 4);
            await Task.Delay(400);
            UpdateProcessStatus();
            RefreshUiFromState();
        }
        catch (Exception ex)
        {
            SetPinnedStatusLine($"启动 bridge 失败: {ex.Message}");
        }
    }

    public bool IsBridgeRunning()
    {
        return Process.GetProcessesByName("openfinger_controller_bridge").Any();
    }

    public async Task StopBridgeAsync()
    {
        try
        {
            var processes = Process.GetProcessesByName("openfinger_controller_bridge");
            if (processes.Length == 0)
            {
                SetPinnedStatusLine("OpenFingerKit 没有在运行。", 4);
                RefreshUiFromState();
                return;
            }

            foreach (var process in processes)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // 已经退出或权限不足都当作"不用再管"，继续处理其余进程。
                }
                finally
                {
                    process.Dispose();
                }
            }

            SetPinnedStatusLine("已停止 OpenFingerKit（控制器桥接）。", 4);
            await Task.Delay(400);
            UpdateProcessStatus();
            RefreshUiFromState();
        }
        catch (Exception ex)
        {
            SetPinnedStatusLine($"停止 OpenFingerKit 失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 状态页那个独立开关：在运行就停，没运行就起。不依赖 SteamVR 的启动流程。
    /// </summary>
    public async Task ToggleBridgeAsync()
    {
        if (IsBridgeRunning())
        {
            await StopBridgeAsync();
            return;
        }

        await StartBridgeAsync();
    }

    public Task StopLegacyServiceAsync()
    {
        try
        {
            if (!StopServiceIfRunning(out var message))
            {
                SetPinnedStatusLine(message);
                return Task.CompletedTask;
            }

            SetPinnedStatusLine(string.IsNullOrWhiteSpace(message) ? "legacy service 已停用。" : message, 4);
            UpdateProcessStatus();
            RefreshUiFromState();
        }
        catch (Exception ex)
        {
            SetPinnedStatusLine($"停用 service 失败: {ex.Message}");
        }

        return Task.CompletedTask;
    }

    public void RepairConfig()
    {
        _config = _configStore.Load();
        _configStore.Save(_config);
        ApplyFingerConfigState();
        CalibrationPageView.ApplyAlgorithmTuning(_config.AlgorithmTuning);
        CalibrationPageView.ApplyJoystickSettings(_config.Joystick);
        CalibrationPageView.ApplyPoseOffsets(_config.PoseOffsets);
        RefreshDisplayedBends(resetFilters: true);
        PublishRuntimeFrame();
        SetPinnedStatusLine("已执行五指配置修正。", 4);
        RefreshUiFromState();
    }

    public void OpenConfig()
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = _configStore.PathValue,
            UseShellExecute = true
        });
    }

    /// <summary>
    /// 只写入左右手角色（不动 Wi-Fi / 引脚），供设备卡片上的"写入配置"使用。
    /// </summary>
    public async Task ApplySelectedDeviceRoleAsync(DeviceVm? device = null)
    {
        try
        {
            var port = _vm.FirmwarePort;
            if (string.IsNullOrWhiteSpace(port))
            {
                SetPinnedStatusLine("没有可用的设备串口，无法写入左右手角色。", 6);
                return;
            }

            var source = device ?? _vm.SelectedDevice;
            var role = string.IsNullOrWhiteSpace(source?.Role) ? _vm.Role : source!.Role;
            role = string.IsNullOrWhiteSpace(role) ? "unknown" : role.Trim().ToLowerInvariant();
            PauseUsbRuntimeReader(TimeSpan.FromSeconds(6));   // 让出串口
            await OpenFingerWire.SendSerialCommandAsync(port, OpenFingerWire.BuildRoleCommand(role));
            // 同步写回本地设备记录并落盘；否则设备列表每 3 秒刷新一次，
            // 会按旧记录重新渲染，看起来像"改完又恢复"。
            var roleTarget = source;
            if (roleTarget is not null)
            {
                roleTarget.Role = role;
                if (PersistDeviceRole(roleTarget, role))
                {
                    _configStore.Save(_config);
                }
            }

            SetPinnedStatusLine($"已写入左右手角色：{role}（未改动 Wi-Fi / 引脚）。", 6);
        }
        catch (Exception ex)
        {
            SetPinnedStatusLine($"写入左右手角色失败: {ex.Message}", 8);
        }
    }

    public async Task ProvisionSelectedDeviceAsync(string wifiPassword)
    {
        if (_deviceActionBusy)
        {
            return;
        }

        try
        {
            SetDeviceActionBusy(true);
            await SendProvisionAsync(wifiPassword);
            await RefreshDevicesAsync(forceSerialProbe: true);
        }
        catch (Exception ex)
        {
            SetPinnedStatusLine(ex.Message);
        }
        finally
        {
            SetDeviceActionBusy(false);
        }
    }

    public async Task IdentifySelectedDeviceAsync()
    {
        if (_deviceActionBusy)
        {
            return;
        }

        try
        {
            SetDeviceActionBusy(true);
            await SendIdentifyAsync();
            await RefreshDevicesAsync();
        }
        catch (Exception ex)
        {
            SetPinnedStatusLine(ex.Message);
        }
        finally
        {
            SetDeviceActionBusy(false);
        }
    }

    public async Task SaveSelectedRoleAsync()
    {
        if (_deviceActionBusy)
        {
            return;
        }

        try
        {
            SetDeviceActionBusy(true);
            await SendRoleAsync();
            await RefreshDevicesAsync();
        }
        catch (Exception ex)
        {
            SetPinnedStatusLine(ex.Message);
        }
        finally
        {
            SetDeviceActionBusy(false);
        }
    }

    public async Task ForgetSelectedDeviceAsync()
    {
        if (_deviceActionBusy)
        {
            return;
        }

        if (_vm.SelectedDevice is null)
        {
            SetPinnedStatusLine("先选择设备。");
            return;
        }

        try
        {
            SetDeviceActionBusy(true);
            var removedDisplayName = _vm.SelectedDevice.DisplayName;
            if (RemoveKnownDevice(_vm.SelectedDevice))
            {
                RemoveVisibleDeviceCard(_vm.SelectedDevice);
                SetPinnedStatusLine($"已删除设备记录：{removedDisplayName}", 4);
            }
            else
            {
                SetPinnedStatusLine("这台设备当前没有已保存记录可删除。", 4);
            }

            await RefreshDevicesAsync(forceSerialProbe: true);
        }
        catch (Exception ex)
        {
            SetPinnedStatusLine(ex.Message);
        }
        finally
        {
            SetDeviceActionBusy(false);
        }
    }

    public void ClearAllLogs()
    {
        _serviceLogLines.Clear();
        _vm.ServiceLog = string.Empty;
        _vm.RawPacketLog = string.Empty;
        _vm.FirmwareOutput = string.Empty;
        _vm.FirmwareFriendlyOutput = string.Empty;
        while (_runtimeLines.TryDequeue(out _))
        {
        }

        RefreshUiFromState();
    }

    /// <param name="forcedPackageId">内部使用：不为空时先切到该固件包再走刷写流程。</param>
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

        var package = ResolveSelectedFirmwarePackage();
        if (package is null)
        {
            SetPinnedStatusLine("请先选择一个可用的固件包。", 4);
            return;
        }

        // 方案 C：引脚配置已在页面上（「引脚配置」卡片），点开始刷写直接读页面，不再弹对话框。
        if (IsImuFirmwarePackage(package))
        {
            // 内置 IMU 包自带推荐接线；本地还没配过时按包里的默认值预填 slot0（手背）
            SeedImuPinsFromPackage(package);

            var imuPanel = FirmwarePageView.ImuPins;
            _vm.FirmwareImuSdaList = imuPanel.ImuSdaList;
            _vm.FirmwareImuSclList = imuPanel.ImuSclList;
            _vm.FirmwareImuMap = imuPanel.ImuMap;
            _vm.FirmwareImuMapList = imuPanel.ImuMapList;

            // 立即落盘，下次打开还在
            _config.Firmware.ImuSdaList = _vm.FirmwareImuSdaList;
            _config.Firmware.ImuSclList = _vm.FirmwareImuSclList;
            _config.Firmware.ImuHz = _vm.FirmwareImuHz;
            _config.Firmware.ImuMap = _vm.FirmwareImuMap;
            _config.Firmware.ImuMapList = _vm.FirmwareImuMapList;
            _configStore.Save(_config);

            RefreshUiFromState();
            // 注意：FlashSelectedFirmwarePackageAsync 内部已经下发过 IMU 配置
            // （它的 IsImuFirmwarePackage 分支会调 ApplyImuConfigAfterFlashAsync），
            // 这里不能再调一次，否则日志里会看到两遍"IMU 配置已下发"、设备也会被重复配置。
            await FlashSelectedFirmwarePackageAsync(package);
            return;
        }

        var selectedTarget = _vm.FirmwareTarget;
        var selectedPackage = _vm.SelectedFirmwarePackage;
        _suspendFirmwareSelectionSync = true;
        try
        {
            // 同型固件（仅版本不同）：把待刷写板子当前的 GPIO 方案复制到页面
            var reuseDevicePins = DeviceMatchesPackageType(package);
            if (reuseDevicePins)
            {
                var device = _vm.SelectedDevice!;
                AppendFriendlyFirmwareLine(
                    $"检测到同型固件（{device.FirmwareVersion} → {package.Version}），已沿用设备当前 GPIO 配置。");
                FirmwarePageView.PotPins.Initialize(_vm, device);
            }

            var potPanel = FirmwarePageView.PotPins;
            if (potPanel.HasBlockingError)
            {
                SetPinnedStatusLine(string.IsNullOrWhiteSpace(potPanel.ValidationMessage)
                    ? "引脚配置有误，请检查后再刷写。"
                    : potPanel.ValidationMessage, 5);
                return;
            }

            _vm.FirmwareTarget = selectedTarget;
            _vm.SelectedFirmwarePackage = selectedPackage ?? package;
            _vm.FirmwareThumbPin = potPanel.ThumbPin;
            _vm.FirmwareIndexPin = potPanel.IndexPin;
            _vm.FirmwareMiddlePin = potPanel.MiddlePin;
            _vm.FirmwareRingPin = potPanel.RingPin;
            _vm.FirmwarePinkyPin = potPanel.PinkyPin;
            _vm.FirmwareTrackingSwitchPin = potPanel.TrackingSwitchPin;
            _vm.FirmwareTrackingSwitchMode = potPanel.TrackingSwitchMode;
            _vm.FirmwareJoystickVrxPin = potPanel.JoystickVrxPin;
            _vm.FirmwareJoystickVryPin = potPanel.JoystickVryPin;
            _vm.FirmwareJoystickSwPin = potPanel.JoystickSwPin;
            _vm.FirmwareBatteryAdcPin = potPanel.BatteryAdcPin;
            _vm.FirmwareBatteryChargePin = potPanel.BatteryChargePin;
            _vm.FirmwareButtonSystemPin = potPanel.ButtonSystemPin;
            _vm.FirmwareButtonAPin = potPanel.ButtonAPin;
            _vm.FirmwareButtonBPin = potPanel.ButtonBPin;
            _vm.FirmwareHapticPin = potPanel.HapticPin;
            _vm.FirmwareHapticDuty = potPanel.HapticDuty;
            _vm.FirmwareHapticPulseMs = potPanel.HapticPulseMs;
            RefreshFirmwareTargetOptions(normalizeSelection: false);
        }
        finally
        {
            _suspendFirmwareSelectionSync = false;
        }

        RefreshUiFromState();
        await FlashSelectedFirmwarePackageAsync(package);
    }

    /// <summary>
    /// 只写入电位器固件的引脚/回报率/摇杆配置，不刷固件。
    /// </summary>
    private async Task ApplyRuntimeConfigOnlyAsync()
    {
        if (!TryPrepareFirmwareConfig(out var firmwareConfig, out var error))
        {
            SetPinnedStatusLine(error, 4);
            return;
        }

        ResetFirmwareLogs();
        SetFirmwareBusy(true, "正在写入设备运行配置...");
        try
        {
            await ApplyRuntimeFirmwareConfigAsync(firmwareConfig);
            AppendFriendlyFirmwareLine("引脚配置已写入设备。");
            SetPinnedStatusLine("引脚配置已写入（未刷写固件）。", 6);
            MaybeShowTrayNotification(
                "配置已写入",
                "仅修改引脚定义，未刷写固件。",
                ClientNotificationKind.Flash,
                Forms.ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            var message = FormatFirmwareFailure("写入配置", ex);
            SetPinnedStatusLine(message, 8);
            AppendFriendlyFirmwareLine(message);
            MaybeShowTrayNotification("写入配置失败", message, ClientNotificationKind.Flash, Forms.ToolTipIcon.Error);
        }
        finally
        {
            SetFirmwareBusy(false);
            RefreshUiFromState();
        }
    }

    /// <summary>
    /// 只写入 IMU 固件的 SDA/SCL/频率/轴向映射，不刷固件。
    /// </summary>
    private async Task ApplyImuConfigOnlyAsync()
    {
        ResetFirmwareLogs();
        await ApplyImuConfigAfterFlashAsync();
        SetPinnedStatusLine("IMU 配置已写入（未刷写固件）。", 6);
        RefreshUiFromState();
    }

    /// <summary>
    /// 目标固件是不是 IMU 包：内置 IMU 包的 id 里带 "-imu-"，显示名里也带 IMU。
    /// </summary>
    private static bool IsImuFirmwarePackage(FirmwarePackageVm package)
    {
        return package.Id.Contains("-imu-", StringComparison.OrdinalIgnoreCase)
            || package.DisplayName.Contains("IMU", StringComparison.OrdinalIgnoreCase);
    }

    public async Task RefreshFirmwareCatalogAsync(bool forceReload = false)
    {
        try
        {
            if (forceReload)
            {
                _vm.FirmwareCatalogStatus = "正在检查固件包...";
                RefreshUiFromState();
            }

            var manifests = await FirmwareCatalogService.LoadBundledCatalogAsync();

            _vm.FirmwarePackages.Clear();
            foreach (var manifest in manifests)
            {
                _vm.FirmwarePackages.Add(FirmwareCatalogService.ToPackageVm(manifest));
            }

            EnsureExternalPackageSentinel();

            // 成功时不显示"已找到 N 个内置固件包"这种提示（列表本身已经说明了），
            // 只在真的一个包都没有时给出诊断信息。
            _vm.FirmwareCatalogStatus = _vm.FirmwarePackages.Count > 1
                ? string.Empty
                : "没有找到内置固件包，请检查 FirmwarePackages 目录。";

            SelectRecommendedFirmwarePackage();
            ApplyPackageSelectionDefaults(forcePackageDefaults: true, forceReportRate: true);
            RebuildVisibleFirmwarePackages();
        }
        catch (Exception ex)
        {
            _vm.FirmwareCatalogStatus = $"固件包检查失败：{ex.Message}";
        }
        finally
        {
            RefreshUiFromState();
        }
    }

    public void NotifyFirmwarePackageSelectionChanged()
    {
        if (_vm.SelectedFirmwarePackage is not null
            && string.Equals(_vm.SelectedFirmwarePackage.Id, ExternalPackageSentinelId, StringComparison.OrdinalIgnoreCase))
        {
            _ = HandleExternalPackageSelectionAsync();
            return;
        }

        _firmwareReportRateUserOverride = false;
        ApplyPackageSelectionDefaults(forcePackageDefaults: true, forceReportRate: true);
        RefreshUiFromState();
    }

    /// <summary>
    /// 引脚卡片上的「POT引脚配置 / IMU引脚配置」按钮：切换模式时同步把目标固件也切过去。
    /// 只切目标板型 + 选一个同类型的包，不动用户在模式内的具体选择。
    /// </summary>
    private void OnPinConfigModeRequested(object? sender, bool isImu)
    {
        var current = ResolveSelectedFirmwarePackage();
        if (current is not null && IsImuFirmwarePackage(current) == isImu)
        {
            return;   // 已经是这个模式，不用动
        }

        // 优先找"同板型 + 同模式"的包；找不到就退而求其次，只要模式一致
        var currentTarget = current is null ? _vm.FirmwareTarget : FirmwareTargetCatalog.NormalizeTarget(current.Target);
        var candidate = _vm.FirmwarePackages.FirstOrDefault(p =>
                            IsImuFirmwarePackage(p) == isImu
                            && string.Equals(
                                FirmwareTargetCatalog.NormalizeTarget(p.Target),
                                currentTarget,
                                StringComparison.OrdinalIgnoreCase))
                        ?? _vm.FirmwarePackages.FirstOrDefault(p => IsImuFirmwarePackage(p) == isImu);

        if (candidate is null)
        {
            SetPinnedStatusLine(
                isImu ? "没有可用的 IMU 固件包，请先刷新固件包列表。" : "没有可用的 POT 固件包，请先刷新固件包列表。",
                4);
            return;
        }

        _vm.SelectedFirmwarePackage = candidate;
        ApplyPackageSelectionDefaults(forcePackageDefaults: true, forceReportRate: true);

        // 立刻刷新按钮高亮和面板内容（不等下一次 RefreshUiFromState）
        _firmwarePinPanelsInitialized = false;
        SyncFirmwarePinConfigPanels();
        RefreshUiFromState();
    }

    private bool _firmwarePinPanelsInitialized;
    private bool _firmwarePinPanelsImuMode;

    private readonly float[] _imuPreviewCurls = new float[5];
    private readonly float[] _imuPreviewSplays = new float[5];

    /// <summary>
    /// 把 IMU 侧的 curl / splay 喂给 IMU 页的单手 3D 预览（只吃 IMU 数据源）。
    /// 预览显示的手必须和实际接入的手套一致：
    /// 切到没有设备的那只手时不喂数据，否则会拿这只手套的数据去驱动另一只手。
    /// </summary>
    private void UpdateImuHandPreview()
    {
        if (ImuPageView is null)
        {
            return;
        }

        var deviceIsRight = !string.Equals(ResolveImuHandSide(), "left", StringComparison.OrdinalIgnoreCase);

        // 预览默认按设备的佩戴方式选左右手（只在第一次生效，之后听用户的）
        ImuPageView.SetDefaultPreviewHand(deviceIsRight);

        // 用户切到了另一只手：那只手没有 IMU，不要拿现有数据去驱动它
        if (ImuPageView.PreviewRight != deviceIsRight)
        {
            ImuPageView.UpdatePreview(_imuPreviewCurls, _imuPreviewSplays, hasData: false,
                deviceIsRight ? "左手没有接入 IMU 手套" : "右手没有接入 IMU 手套");
            return;
        }

        var fresh = _quatSeen[0] && (DateTime.UtcNow - _quatUpdatedUtc[0]).TotalSeconds <= 2.0;
        if (!fresh)
        {
            ImuPageView.UpdatePreview(_imuPreviewCurls, _imuPreviewSplays, hasData: false,
                "等待 IMU 数据…（手背 IMU 无数据时不绘制）");
            return;
        }

        for (var i = 0; i < 5; i++)
        {
            _imuPreviewCurls[i] = (float)Math.Clamp(_imuCurl[i], 0.0, 1.0);
            _imuPreviewSplays[i] = (float)Math.Clamp(_imuSplay[i], -1.0, 1.0);
        }

        ImuPageView.UpdatePreview(_imuPreviewCurls, _imuPreviewSplays, hasData: true);
    }

    /// <summary>
    /// 引脚卡片上的「固件写入」：等同原来的「开始刷写」。
    /// </summary>
    private async void OnPanelFlashFirmwareRequested(object? sender, EventArgs e)
    {
        await StartFirmwareFlowAsync();
    }

    /// <summary>引脚卡片上的「验证设备」：重新读取板子固件信息。</summary>
    private async void OnPanelReverifyRequested(object? sender, EventArgs e)
    {
        await ReverifySelectedFirmwareAsync();
    }

    /// <summary>引脚卡片上的「清空日志」。</summary>
    private void OnPanelClearLogRequested(object? sender, EventArgs e)
    {
        ClearAllLogs();
    }

    /// <summary>引脚卡片上的「引脚配置写入」：只把引脚配置下发给设备，不写固件。</summary>
    private async void OnPanelWritePinConfigRequested(object? sender, EventArgs e)
    {
        var package = ResolveSelectedFirmwarePackage();
        if (package is null)
        {
            SetPinnedStatusLine("请先选择一个可用的固件包。", 4);
            return;
        }

        var port = ResolvePinConfigReadPort();
        if (string.IsNullOrWhiteSpace(port))
        {
            SetPinnedStatusLine("请先在刷写设置里选择一个串口。", 4);
            return;
        }

        if (IsImuFirmwarePackage(package))
        {
            var imuPanel = FirmwarePageView.ImuPins;
            _vm.FirmwareImuSdaList = imuPanel.ImuSdaList;
            _vm.FirmwareImuSclList = imuPanel.ImuSclList;
            _vm.FirmwareImuMap = imuPanel.ImuMap;
            _vm.FirmwareImuMapList = imuPanel.ImuMapList;

            _config.Firmware.ImuSdaList = _vm.FirmwareImuSdaList;
            _config.Firmware.ImuSclList = _vm.FirmwareImuSclList;
            _config.Firmware.ImuHz = _vm.FirmwareImuHz;
            _config.Firmware.ImuMap = _vm.FirmwareImuMap;
            _config.Firmware.ImuMapList = _vm.FirmwareImuMapList;
            _configStore.Save(_config);

            await ApplyImuConfigOnlyAsync();
            return;
        }

        var potPanel = FirmwarePageView.PotPins;
        if (potPanel.HasBlockingError)
        {
            SetPinnedStatusLine(string.IsNullOrWhiteSpace(potPanel.ValidationMessage)
                ? "引脚配置有误，请检查后再写入。"
                : potPanel.ValidationMessage, 5);
            return;
        }

        _vm.FirmwareThumbPin = potPanel.ThumbPin;
        _vm.FirmwareIndexPin = potPanel.IndexPin;
        _vm.FirmwareMiddlePin = potPanel.MiddlePin;
        _vm.FirmwareRingPin = potPanel.RingPin;
        _vm.FirmwarePinkyPin = potPanel.PinkyPin;
        _vm.FirmwareTrackingSwitchPin = potPanel.TrackingSwitchPin;
        _vm.FirmwareTrackingSwitchMode = potPanel.TrackingSwitchMode;
        _vm.FirmwareJoystickVrxPin = potPanel.JoystickVrxPin;
        _vm.FirmwareJoystickVryPin = potPanel.JoystickVryPin;
        _vm.FirmwareJoystickSwPin = potPanel.JoystickSwPin;
        _vm.FirmwareBatteryAdcPin = potPanel.BatteryAdcPin;
        _vm.FirmwareBatteryChargePin = potPanel.BatteryChargePin;
        _vm.FirmwareButtonSystemPin = potPanel.ButtonSystemPin;
        _vm.FirmwareButtonAPin = potPanel.ButtonAPin;
        _vm.FirmwareButtonBPin = potPanel.ButtonBPin;
        _vm.FirmwareHapticPin = potPanel.HapticPin;
        _vm.FirmwareHapticDuty = potPanel.HapticDuty;
        _vm.FirmwareHapticPulseMs = potPanel.HapticPulseMs;

        await ApplyRuntimeConfigOnlyAsync();
    }

    /// <summary>
    /// 「读取配置」：从串口读一次 OFSTATUS，把板子当前的引脚配置填回引脚卡片。
    /// 优先用固件页选中的刷写串口，其次用设备页选中的设备串口。
    /// </summary>
    private async void OnReadPinConfigRequested(object? sender, EventArgs e)
    {
        var port = ResolvePinConfigReadPort();
        if (string.IsNullOrWhiteSpace(port))
        {
            SetPinnedStatusLine("读取配置失败：请先在刷写设置里选择一个串口。", 5);
            return;
        }

        var wasBusy = _firmwareBusy;
        if (!wasBusy)
        {
            SetFirmwareBusy(true, "正在读取设备引脚配置...");
        }

        PauseUsbRuntimeReader(TimeSpan.FromSeconds(6));   // 让出串口
        try
        {
            var status = await OpenFingerWire.QuerySerialStatusAsync(port);
            CacheSerialStatus(port, status, DateTime.UtcNow);
            if (_vm.SelectedDevice is not null
                && string.Equals(_vm.SelectedDevice.SerialPort, port, StringComparison.OrdinalIgnoreCase))
            {
                UpdateKnownDeviceFromStatus(_vm.SelectedDevice, status);
            }

            var isImu = IsImuFirmwarePackage(ResolveSelectedFirmwarePackage());
            if (isImu)
            {
                FirmwarePageView.ImuPins.Initialize(
                    status.ImuSdaList,
                    status.ImuSclList,
                    status.ImuMapList,
                    "x,y,z",
                    FirmwareTargetCatalog.NormalizeTarget(status.BoardTarget ?? _vm.FirmwareTarget));

                // 回报率也一并读回来：IMU 固件用的是 imu_hz（30/50/100），
                // 不要再去动 FirmwareReportRateHz —— 那是 POT 的 report_hz，
                // 改动它会把 POT 的回报率一起带偏。
                if (status.ImuHz > 0)
                {
                    _vm.FirmwareImuHz = status.ImuHz;
                    _config.Firmware.ImuHz = status.ImuHz;
                }

                _vm.FirmwareImuSdaList = FirmwarePageView.ImuPins.ImuSdaList;
                _vm.FirmwareImuSclList = FirmwarePageView.ImuPins.ImuSclList;
                _vm.FirmwareImuMapList = FirmwarePageView.ImuPins.ImuMapList;
                _vm.FirmwareImuMap = FirmwarePageView.ImuPins.ImuMap;
                SetPinnedStatusLine(
                    $"已读取 {port}：SDA=[{_vm.FirmwareImuSdaList}] SCL=[{_vm.FirmwareImuSclList}] "
                    + $"{status.ImuHz}Hz", 5);
            }
            else
            {
                ApplyDashboardToPotPanel(status);
                SetPinnedStatusLine($"已读取 {port}：手指引脚 {status.ThumbPin}/{status.IndexPin}/"
                    + $"{status.MiddlePin}/{status.RingPin}/{status.PinkyPin}", 5);
            }

            RefreshUiFromState();
        }
        catch (Exception ex)
        {
            SetPinnedStatusLine($"读取配置失败：{ex.Message}", 5);
            AppendFriendlyFirmwareLine($"读取配置失败（{port}）：{ex.Message}");
        }
        finally
        {
            if (!wasBusy)
            {
                SetFirmwareBusy(false, null);
            }
        }
    }

    /// <summary>把 OFSTATUS 里的引脚字段灌进 POT 面板的各个下拉框。</summary>
    private void ApplyDashboardToPotPanel(SerialStatusDto status)
    {
        _vm.FirmwareThumbPin = status.ThumbPin;
        _vm.FirmwareIndexPin = status.IndexPin;
        _vm.FirmwareMiddlePin = status.MiddlePin;
        _vm.FirmwareRingPin = status.RingPin;
        _vm.FirmwarePinkyPin = status.PinkyPin;
        _vm.FirmwareTrackingSwitchPin = status.TrackingSwitchPin;
        _vm.FirmwareJoystickVrxPin = status.JoystickVrxPin;
        _vm.FirmwareJoystickVryPin = status.JoystickVryPin;
        _vm.FirmwareJoystickSwPin = status.JoystickSwPin;
        _vm.FirmwareBatteryAdcPin = status.BatteryAdcPin;
        _vm.FirmwareBatteryChargePin = status.BatteryChargePin;
        _vm.FirmwareHapticPin = status.HapticPin;
        _vm.FirmwareButtonSystemPin = status.ButtonSystemPin;
        _vm.FirmwareButtonAPin = status.ButtonAPin;
        _vm.FirmwareButtonBPin = status.ButtonBPin;

        // POT 固件的回报率走 report_hz
        if (status.ReportHz > 0)
        {
            SetFirmwareReportRateSilently(status.ReportHz, markUserOverride: false);
        }

        // 用读到的值重建面板；不传 device，让 Initialize 走 VM 分支
        FirmwarePageView.PotPins.Initialize(_vm);
    }

    /// <summary>读配置时用哪个串口：优先刷写页选的，其次设备页选的。</summary>
    private string? ResolvePinConfigReadPort()
    {
        if (!string.IsNullOrWhiteSpace(_vm.FirmwarePort))
        {
            return _vm.FirmwarePort;
        }

        return _vm.SelectedDevice?.SerialPort;
    }

    /// <summary>
    /// 引脚配置卡片：按当前选中的固件包切换 IMU / POT 两种面板，
    /// 并在第一次进入页面时把配置灌进去（之后保持用户编辑的内容）。
    /// </summary>
    private void SyncFirmwarePinConfigPanels()
    {
        var package = ResolveSelectedFirmwarePackage();
        var isImu = package is not null && IsImuFirmwarePackage(package);
        FirmwarePageView.UpdatePinConfigMode(isImu);

        // 只有"第一次"或"模式真的变了"才重建控件内容，避免每帧刷新覆盖用户正在改的值
        if (_firmwarePinPanelsInitialized && _firmwarePinPanelsImuMode == isImu)
        {
            return;
        }

        _firmwarePinPanelsInitialized = true;
        _firmwarePinPanelsImuMode = isImu;

        if (isImu)
        {
            FirmwarePageView.ImuPins.Initialize(
                _vm.FirmwareImuSdaList,
                _vm.FirmwareImuSclList,
                _vm.FirmwareImuMapList,
                string.IsNullOrWhiteSpace(_vm.FirmwareImuMap) ? "x,y,z" : _vm.FirmwareImuMap,
                _vm.FirmwareTarget);
        }
        else
        {
            FirmwarePageView.PotPins.Initialize(_vm);
        }
    }

    /// <summary>"从外部选择固件…"这一项的内部 Id。</summary>
    private const string ExternalPackageSentinelId = "__external_package__";

    /// <summary>在固件包列表末尾插入"从外部选择固件…"。</summary>
    private void EnsureExternalPackageSentinel()
    {
        if (_vm.FirmwarePackages.Any(item =>
                string.Equals(item.Id, ExternalPackageSentinelId, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        _vm.FirmwarePackages.Add(new FirmwarePackageVm
        {
            Id = ExternalPackageSentinelId,
            DisplayName = "从外部选择固件…",
            Summary = "从外部选择固件…",
            Target = FirmwareTargetCatalog.Esp32S3,
            Version = string.Empty
        });
    }

    /// <summary>选中"从外部选择固件…"：弹文件框 → 解压/读清单 → 加进列表并选中。</summary>
    private async Task HandleExternalPackageSelectionAsync()
    {
        var fallback = _vm.FirmwarePackages.FirstOrDefault(item =>
            !string.Equals(item.Id, ExternalPackageSentinelId, StringComparison.OrdinalIgnoreCase));

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择外部固件包",
            Filter = "固件包 (*.zip)|*.zip|固件清单 (manifest.json)|manifest.json|所有文件 (*.*)|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) != true)
        {
            _vm.SelectedFirmwarePackage = fallback;
            return;
        }

        try
        {
            var path = dialog.FileName;
            string manifestPath;

            if (string.Equals(Path.GetFileName(path), "manifest.json", StringComparison.OrdinalIgnoreCase))
            {
                manifestPath = path;
            }
            else
            {
                var targetDir = Path.Combine(Path.GetTempPath(), "OpenFinger", "external", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(targetDir);
                System.IO.Compression.ZipFile.ExtractToDirectory(path, targetDir, overwriteFiles: true);

                manifestPath = Directory
                    .EnumerateFiles(targetDir, "manifest.json", SearchOption.AllDirectories)
                    .FirstOrDefault()
                    ?? throw new InvalidOperationException("压缩包里没有 manifest.json。");
            }

            var manifest = FirmwareCatalogService.LoadManifestOrThrow(manifestPath);
            var package = FirmwareCatalogService.ToPackageVm(manifest);

            // 插在"外部选择"项之前
            var insertAt = _vm.FirmwarePackages.Count;
            for (var i = 0; i < _vm.FirmwarePackages.Count; i++)
            {
                if (string.Equals(_vm.FirmwarePackages[i].Id, ExternalPackageSentinelId, StringComparison.OrdinalIgnoreCase))
                {
                    insertAt = i;
                    break;
                }
            }

            _vm.FirmwarePackages.Insert(insertAt, package);
            _vm.SelectedFirmwarePackage = package;
            _config.Firmware.LastPackageId = package.Id;
            _configStore.Save(_config);

            // 外部包的板型可能和当前选中的板型不同；重建可见列表，
            // 并把目标板型切到该包的板型，否则下拉里看不到刚载入的包。
            _vm.FirmwareTarget = FirmwareTargetCatalog.NormalizeTarget(package.Target);
            RebuildVisibleFirmwarePackages();

            AppendLog($"已载入外部固件包：{package.Summary}");
            SetPinnedStatusLine($"已载入外部固件包：{package.DisplayName}", 5);
            ApplyPackageSelectionDefaults(forcePackageDefaults: true, forceReportRate: true);
            RefreshUiFromState();
        }
        catch (Exception ex)
        {
            SetPinnedStatusLine($"载入外部固件包失败：{ex.Message}", 8);
            AppendLog($"载入外部固件包失败：{ex.Message}");
            _vm.SelectedFirmwarePackage = fallback;
        }

        await Task.CompletedTask;
    }

    public async Task ReverifySelectedFirmwareAsync()
    {
        if (string.IsNullOrWhiteSpace(_vm.FirmwarePort))
        {
            SetPinnedStatusLine("请先选择需要验证的串口。", 4);
            return;
        }

        try
        {
            SetFirmwareBusy(true, "正在读取设备固件信息...");
            AppendFriendlyFirmwareLine($"正在验证 {_vm.FirmwarePort} 上的设备信息...");

            // USB 运行时读取器会一直占着串口，verify 打开端口就会失败（表现为反复重试、最终报错）。
            // 和刷写/写配置一样，先把串口让出来。
            PauseUsbRuntimeReader(TimeSpan.FromSeconds(6));

            var payload = await FirmwareToolClient.RunJsonAsync("verify", "--port", _vm.FirmwarePort);
            if (!(payload["ok"]?.GetValue<bool>() ?? false))
            {
                var fallbackMessage = payload["message"]?.GetValue<string>() ?? "设备没有返回固件状态。";
                throw new InvalidOperationException(await ResolveFirmwareVerificationFailureMessageAsync(_vm.FirmwarePort, fallbackMessage));
            }

            UpdateFirmwareDetectionFromToolPayload(payload);
            AppendFriendlyFirmwareLine($"验证完成：{BuildDetectedFirmwareSummary()}");
            SetPinnedStatusLine("设备固件信息已更新。", 4);
        }
        catch (Exception ex)
        {
            SetPinnedStatusLine($"读取设备固件信息失败：{ex.Message}", 6);
        }
        finally
        {
            SetFirmwareBusy(false);
            RefreshUiFromState();
        }
    }

    public void SetProMode(bool enabled)
    {
        _vm.ProMode = enabled;
        _config.Ui.ProMode = enabled;
        _configStore.Save(_config);
        FirmwarePageView.SetProMode(enabled);
        StatusPageView.SetProMode(enabled);
        StatusPageView.SetProMode(enabled);
        RefreshUiFromState();
    }

    public Task StartHandCalibrationAsync(string side)
    {
        var normalizedSide = string.Equals(side, "left", StringComparison.OrdinalIgnoreCase) ? "left" : "right";
        var fingers = normalizedSide == "left" ? _vm.LeftFingers : _vm.RightFingers;
        var handConfig = normalizedSide == "left" ? _config.Hands.Left : _config.Hands.Right;
        var timerWasEnabled = _refreshTimer.IsEnabled;
        var portTimerWasEnabled = _portAgeTimer.IsEnabled;
        if (timerWasEnabled)
        {
            _refreshTimer.Stop();
        }

        if (portTimerWasEnabled)
        {
            _portAgeTimer.Stop();
        }

        try
        {
            var window = new HandCalibrationDialog(normalizedSide, fingers, handConfig)
            {
                Owner = this
            };

            if (window.ShowDialog() == true)
            {
                _config = _configStore.Load();
                var targetHand = normalizedSide == "left" ? _config.Hands.Left : _config.Hands.Right;
                foreach (var result in window.Results)
                {
                    if (!targetHand.Fingers.TryGetValue(result.FingerName, out var finger))
                    {
                        finger = new FingerConfig();
                        targetHand.Fingers[result.FingerName] = finger;
                    }

                    finger.CalibratedOpenRaw = result.OpenRaw;
                    finger.CalibratedClosedRaw = result.ClosedRaw;
                    finger.CenterRaw = (result.OpenRaw + result.ClosedRaw) / 2;
                    finger.Direction = result.ClosedRaw >= result.OpenRaw ? "positive" : "negative";
                }

                SyncKnownCalibrationStates();
                _configStore.Save(_config);
                RefreshDisplayedBends(resetFilters: true);
                PublishRuntimeFrame();
                SetPinnedStatusLine($"{(normalizedSide == "left" ? "左手" : "右手")}校准已保存，运行时会自动应用。", 6);
                RefreshUiFromState();
            }
        }
        finally
        {
            if (timerWasEnabled)
            {
                _refreshTimer.Start();
            }

            if (portTimerWasEnabled)
            {
                _portAgeTimer.Start();
            }
        }

        return Task.CompletedTask;
    }

    public async Task StartSyncCalibrationAsync()
    {
        var openCapturePrompt = MessageBox.Show(
            "请先把双手完全张开并保持稳定，然后点击“确定”记录张开值。",
            "OpenFinger 校准",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Information);

        if (openCapturePrompt != MessageBoxResult.OK)
        {
            SetPinnedStatusLine("已取消校准。", 3);
            return;
        }

        var openLeft = CaptureFingerSnapshot(_vm.LeftFingers);
        var openRight = CaptureFingerSnapshot(_vm.RightFingers);

        var closeCapturePrompt = MessageBox.Show(
            "现在请把双手尽量握拳并保持稳定，然后点击“确定”记录握拳值。",
            "OpenFinger 校准",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Information);

        if (closeCapturePrompt != MessageBoxResult.OK)
        {
            SetPinnedStatusLine("已取消校准。", 3);
            return;
        }

        var closeLeft = CaptureFingerSnapshot(_vm.LeftFingers);
        var closeRight = CaptureFingerSnapshot(_vm.RightFingers);

        PersistCalibration("left", openLeft, closeLeft);
        PersistCalibration("right", openRight, closeRight);
        SyncKnownCalibrationStates();

        _configStore.Save(_config);
        RefreshDisplayedBends(resetFilters: true);
        PublishRuntimeFrame();
        SetPinnedStatusLine("双手校准已保存，运行时会自动应用。", 6);
        RefreshUiFromState();
    }

    public void ResetCalibration()
    {
        foreach (var hand in new[] { _config.Hands.Left, _config.Hands.Right })
        {
            foreach (var finger in hand.Fingers.Values)
            {
                finger.CalibratedOpenRaw = -1;
                finger.CalibratedClosedRaw = -1;
                finger.CenterRaw = 2048;
                finger.Direction = "auto";
            }
        }

        SyncKnownCalibrationStates();
        _configStore.Save(_config);
        RefreshDisplayedBends(resetFilters: true);
        ResetObservedRanges(_vm.LeftFingers);
        ResetObservedRanges(_vm.RightFingers);
        SetPinnedStatusLine("已重置双手校准。", 4);
        RefreshUiFromState();
    }

    public void UpdateAlgorithmTuning(AlgorithmTuningConfig tuning)
    {
        _config.AlgorithmTuning.SensitivityLevel = Math.Clamp(Math.Round(tuning.SensitivityLevel), 1, 3);
        _config.AlgorithmTuning.AntiShakeLevel = Math.Clamp(Math.Round(tuning.AntiShakeLevel), 1, 3);
        _config.AlgorithmTuning.SmoothingAlpha = Math.Clamp(tuning.SmoothingAlpha, 0.05, 1.0);
        _config.AlgorithmTuning.DeadzonePercent = Math.Clamp(tuning.DeadzonePercent, 0, 15);
        _config.AlgorithmTuning.KalmanQ = Math.Clamp(tuning.KalmanQ, 0.001, 0.1);

        foreach (var hand in new[] { _config.Hands.Left, _config.Hands.Right })
        {
            foreach (var fingerName in FingerNames)
            {
                if (!hand.Fingers.TryGetValue(fingerName, out var fingerConfig))
                {
                    fingerConfig = new FingerConfig();
                    hand.Fingers[fingerName] = fingerConfig;
                }

                fingerConfig.SmoothingAlpha = _config.AlgorithmTuning.SmoothingAlpha;
                fingerConfig.Deadzone = _config.AlgorithmTuning.DeadzonePercent / 100.0;
            }
        }

        _configStore.Save(_config);
        RefreshDisplayedBends(resetFilters: true);
        PublishRuntimeFrame();
        RefreshUiFromState();
    }

    public void UpdateJoystickSettings(string side, string axisMode, string clickAction, string orientation, double deadzonePercent)
    {
        var settings = GetJoystickSettings(side);
        settings.SteamVrAxisMode = JoystickSteamVrCatalog.IsValidAxisMode(axisMode)
            ? axisMode
            : JoystickSteamVrCatalog.AxisJoystick;
        settings.SteamVrClickAction = JoystickSteamVrCatalog.IsValidClickAction(clickAction)
            ? clickAction
            : JoystickSteamVrCatalog.ClickJoystick;
        settings.Orientation = JoystickOrientationCatalog.IsValid(orientation)
            ? orientation
            : JoystickOrientationCatalog.Normal;
        settings.DeadzonePercent = Math.Clamp(deadzonePercent, 0, 40);
        PersistJoystickSettings();
    }

    public bool CaptureJoystickCenter(string side)
    {
        var cache = SnapshotRuntimeCache(side);
        if (cache.JoystickRawX < 0 && cache.JoystickRawY < 0)
        {
            SetPinnedStatusLine($"{(IsLeftSide(side) ? "左手" : "右手")}当前没有摇杆原始数据，无法记录中心点。", 4);
            return false;
        }

        var settings = GetJoystickSettings(side);
        settings.CenterRawX = cache.JoystickRawX >= 0 ? cache.JoystickRawX : settings.CenterRawX;
        settings.CenterRawY = cache.JoystickRawY >= 0 ? cache.JoystickRawY : settings.CenterRawY;
        PersistJoystickSettings();
        SetPinnedStatusLine($"{(IsLeftSide(side) ? "左手" : "右手")}摇杆中心已记录。", 4);
        return true;
    }

    public Task<bool> AutoCalibrateJoystickDirectionAsync(string side)
    {
        var cache = SnapshotRuntimeCache(side);
        if (cache.JoystickRawX < 0 || cache.JoystickRawY < 0)
        {
            SetPinnedStatusLine($"{(IsLeftSide(side) ? "左手" : "右手")}当前没有可用摇杆数据，先确认摇杆已经接好并正在输入。", 4);
            return Task.FromResult(false);
        }

        var dialog = new JoystickDirectionCalibrationDialog(side, () =>
        {
            var snapshot = SnapshotRuntimeCache(side);
            return new JoystickDirectionCalibrationDialog.RawJoystickSnapshot(
                snapshot.JoystickRawX,
                snapshot.JoystickRawY,
                snapshot.JoystickRawX >= 0 && snapshot.JoystickRawY >= 0);
        })
        {
            Owner = this
        };

        var result = dialog.ShowDialog() == true;
        if (!result)
        {
            return Task.FromResult(false);
        }

        var settings = GetJoystickSettings(side);
        settings.CenterRawX = dialog.ResultCenterRawX;
        settings.CenterRawY = dialog.ResultCenterRawY;
        settings.Orientation = dialog.ResultOrientation;
        PersistJoystickSettings();

        var orientationLabel = JoystickOrientationCatalog.Options.FirstOrDefault(option =>
            string.Equals(option.Value, dialog.ResultOrientation, StringComparison.OrdinalIgnoreCase))?.Label ?? dialog.ResultOrientation;
        SetPinnedStatusLine($"{(IsLeftSide(side) ? "左手" : "右手")}摇杆方向已自动校准为“{orientationLabel}”。", 4);
        return Task.FromResult(true);
    }

    public void ResetJoystickCalibration(string side)
    {
        var settings = GetJoystickSettings(side);
        settings.CenterRawX = -1;
        settings.CenterRawY = -1;
        settings.Orientation = JoystickOrientationCatalog.Normal;
        settings.DeadzonePercent = 8;
        PersistJoystickSettings();
        SetPinnedStatusLine($"{(IsLeftSide(side) ? "左手" : "右手")}摇杆校准已恢复默认。", 4);
    }

    public JoystickHandSettings CloneJoystickSettings(string side)
    {
        var settings = GetJoystickSettings(side);
        return new JoystickHandSettings
        {
            SteamVrAxisMode = settings.SteamVrAxisMode,
            SteamVrClickAction = settings.SteamVrClickAction,
            CenterRawX = settings.CenterRawX,
            CenterRawY = settings.CenterRawY,
            Orientation = settings.Orientation,
            DeadzonePercent = settings.DeadzonePercent
        };
    }

    private void PersistJoystickSettings()
    {
        _configStore.Save(_config);
        CalibrationPageView.ApplyJoystickSettings(_config.Joystick);
        PublishRuntimeFrame();
        RefreshUiFromState();
    }

    public void UpdatePoseOffset(string side, ControllerPoseOffsetConfig offset)
    {
        var target = GetPoseOffset(side);
        target.PositionX = Math.Clamp(double.IsFinite(offset.PositionX) ? offset.PositionX : 0.0, -1.0, 1.0);
        target.PositionY = Math.Clamp(double.IsFinite(offset.PositionY) ? offset.PositionY : 0.0, -1.0, 1.0);
        target.PositionZ = Math.Clamp(double.IsFinite(offset.PositionZ) ? offset.PositionZ : 0.0, -1.0, 1.0);
        target.RotationPitch = Math.Clamp(double.IsFinite(offset.RotationPitch) ? offset.RotationPitch : 0.0, -180.0, 180.0);
        target.RotationYaw = Math.Clamp(double.IsFinite(offset.RotationYaw) ? offset.RotationYaw : 0.0, -180.0, 180.0);
        target.RotationRoll = Math.Clamp(double.IsFinite(offset.RotationRoll) ? offset.RotationRoll : 0.0, -180.0, 180.0);

        _configStore.Save(_config);
        CalibrationPageView.ApplyPoseOffsets(_config.PoseOffsets);
        PublishRuntimeFrame();
        SetPinnedStatusLine($"{(IsLeftSide(side) ? "左手" : "右手")} 6DoF 偏移已保存。", 3);
    }

    public void ResetPoseOffset(string side)
    {
        var target = GetPoseOffset(side);
        target.PositionX = 0;
        target.PositionY = 0;
        target.PositionZ = 0;
        target.RotationPitch = 0;
        target.RotationYaw = 0;
        target.RotationRoll = 0;

        _configStore.Save(_config);
        CalibrationPageView.ApplyPoseOffsets(_config.PoseOffsets);
        PublishRuntimeFrame();
        SetPinnedStatusLine($"{(IsLeftSide(side) ? "左手" : "右手")} 6DoF 偏移已重置。", 3);
    }

    public ControllerPoseOffsetConfig ClonePoseOffset(string side)
    {
        var offset = GetPoseOffset(side);
        return new ControllerPoseOffsetConfig
        {
            PositionX = offset.PositionX,
            PositionY = offset.PositionY,
            PositionZ = offset.PositionZ,
            RotationPitch = offset.RotationPitch,
            RotationYaw = offset.RotationYaw,
            RotationRoll = offset.RotationRoll
        };
    }

    private ControllerPoseOffsetConfig GetPoseOffset(string side)
    {
        _config.PoseOffsets ??= new ControllerPoseOffsetsConfig();
        _config.PoseOffsets.Left ??= new ControllerPoseOffsetConfig();
        _config.PoseOffsets.Right ??= new ControllerPoseOffsetConfig();
        return IsLeftSide(side) ? _config.PoseOffsets.Left : _config.PoseOffsets.Right;
    }

    private JoystickHandSettings GetJoystickSettings(string side)
    {
        return IsLeftSide(side) ? _config.Joystick.Left : _config.Joystick.Right;
    }

    private static bool IsLeftSide(string side)
    {
        return string.Equals(side, "left", StringComparison.OrdinalIgnoreCase);
    }

    private static Dictionary<string, int> CaptureFingerSnapshot(IReadOnlyList<FingerRuntimeVm> fingers)
    {
        var snapshot = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var finger in fingers)
        {
            snapshot[finger.Name] = finger.Raw;
        }

        return snapshot;
    }

    private void PersistCalibration(string side, IReadOnlyDictionary<string, int> openRaw, IReadOnlyDictionary<string, int> closedRaw)
    {
        var hand = string.Equals(side, "left", StringComparison.OrdinalIgnoreCase) ? _config.Hands.Left : _config.Hands.Right;
        foreach (var fingerName in new[] { "thumb", "index", "middle", "ring", "pinky" })
        {
            if (!hand.Fingers.TryGetValue(fingerName, out var fingerConfig))
            {
                fingerConfig = new FingerConfig();
                hand.Fingers[fingerName] = fingerConfig;
            }

            var openValue = openRaw.TryGetValue(fingerName, out var capturedOpen) ? capturedOpen : -1;
            var closedValue = closedRaw.TryGetValue(fingerName, out var capturedClosed) ? capturedClosed : -1;
            if (openValue < 0 || closedValue < 0 || openValue == closedValue)
            {
                continue;
            }

            fingerConfig.CalibratedOpenRaw = openValue;
            fingerConfig.CalibratedClosedRaw = closedValue;
            fingerConfig.CenterRaw = (openValue + closedValue) / 2;
            fingerConfig.Direction = closedValue >= openValue ? "positive" : "negative";
        }
    }

    private async Task RefreshDevicesAsync(bool ignoreFirmwareBusy = false, bool forceSerialProbe = false, string? forceProbePort = null)
    {
        if (_refreshDevicesBusy)
        {
            return;
        }

        _refreshDevicesBusy = true;
        try
        {
            if (_firmwareBusy && !ignoreFirmwareBusy)
            {
                return;
            }

            var selectedDevice = CloneDeviceIdentity(_vm.SelectedDevice);
            var selectedId = selectedDevice?.Id;
            var devices = new List<DiscoveryDevice>();
            var nowUtc = DateTime.UtcNow;
            var shouldRefreshProcess = forceSerialProbe
                || (nowUtc - _lastProcessStatusRefreshUtc) >= ProcessStatusRefreshInterval;
            var processTask = shouldRefreshProcess
                ? Task.Run(ReadProcessStatusSnapshot)
                : null;
            var availablePorts = await GetAvailablePortsSnapshotAsync(nowUtc, forceSerialProbe);
            var hasRecentRuntimeData = HasRecentRuntimeData(nowUtc);
            if (ShouldDeferFullDeviceRefresh(nowUtc, forceSerialProbe || !string.IsNullOrWhiteSpace(forceProbePort), hasRecentRuntimeData))
            {
                return;
            }

            // 指定了单个端口（如刚刷完的那台设备）时只强探它，其它端口仍走缓存
            var probeOnlyPort = !string.IsNullOrWhiteSpace(forceProbePort);
            var shouldProbeSerialNow = !probeOnlyPort
                && (forceSerialProbe
                    || _lastSerialProbeUtc == DateTime.MinValue
                    || (!hasRecentRuntimeData && (nowUtc - _lastSerialProbeUtc) >= SerialProbeInterval));

            if (shouldProbeSerialNow)
            {
                _lastSerialProbeUtc = nowUtc;
            }

            PruneSerialStatusCache(nowUtc);
            PruneHeartbeatCache(nowUtc);
            var serialCacheSnapshot = _serialStatusByPort.ToDictionary(item => item.Key, item => item.Value, StringComparer.OrdinalIgnoreCase);
            var serialSeenSnapshot = _serialStatusSeenByPort.ToDictionary(item => item.Key, item => item.Value, StringComparer.OrdinalIgnoreCase);
            var portProbeResults = availablePorts.Count == 0
                ? Array.Empty<SerialProbeResult>()
                : await Task.WhenAll(availablePorts.Select(port =>
                    ProbeSerialPortAsync(
                        port,
                        shouldProbeSerialNow
                        || (probeOnlyPort && string.Equals(port, forceProbePort, StringComparison.OrdinalIgnoreCase)),
                        nowUtc,
                        serialCacheSnapshot,
                        serialSeenSnapshot)));

            if (processTask is not null)
            {
                ApplyProcessStatusSnapshot(await processTask);
                _lastProcessStatusRefreshUtc = nowUtc;
            }

            foreach (var probe in portProbeResults)
            {
                if (!string.IsNullOrWhiteSpace(probe.ErrorMessage))
                {
                    AppendLog(probe.ErrorMessage!);
                }

                if (probe.Status is null)
                {
                    continue;
                }

                CacheSerialStatus(probe.Port, probe.Status, nowUtc);
            }

            var allowNetworkReachabilityProbe = !hasRecentRuntimeData
                || DevicesPageView.Visibility == Visibility.Visible
                || FirmwarePageView.Visibility == Visibility.Visible
                || StatusPageView.Visibility == Visibility.Visible
                || StatusPageView.Visibility == Visibility.Visible;
            var reachabilityCandidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var probe in portProbeResults)
            {
                if (probe.Status is null)
                {
                    continue;
                }

                var savedStaIp = FindSavedStaIp(probe.Status.Mac, probe.Status.Device, probe.Port);
                var heartbeatStatus = GetRecentHeartbeatStatus(probe.Status.Mac, probe.Status.Device, PreferStaIp(probe.Status.StaIp, savedStaIp), nowUtc);
                var resolvedStaIp = PreferStaIp(heartbeatStatus?.StaIp, PreferStaIp(probe.Status.StaIp, savedStaIp));
                if (!string.IsNullOrWhiteSpace(resolvedStaIp))
                {
                    reachabilityCandidates.Add(resolvedStaIp);
                }
            }

            foreach (var saved in _config.Devices)
            {
                var heartbeatStatus = GetRecentHeartbeatStatus(saved.Mac, saved.Name, saved.StaIp, nowUtc);
                var cachedStatus = heartbeatStatus ?? GetSavedDeviceCachedStatus(saved, nowUtc);
                var savedStaIp = PreferStaIp(cachedStatus?.StaIp, saved.StaIp);
                if (!string.IsNullOrWhiteSpace(savedStaIp))
                {
                    reachabilityCandidates.Add(savedStaIp);
                }
            }

            var wifiReachableSnapshot = _wifiReachableByIp.ToDictionary(item => item.Key, item => item.Value, StringComparer.OrdinalIgnoreCase);
            var wifiReachableSeenSnapshot = _wifiReachableSeenByIp.ToDictionary(item => item.Key, item => item.Value, StringComparer.OrdinalIgnoreCase);
            var reachabilityResults = await ProbeReachabilityBatchAsync(
                reachabilityCandidates,
                nowUtc,
                wifiReachableSnapshot,
                wifiReachableSeenSnapshot,
                allowNetworkReachabilityProbe);

            foreach (var probe in reachabilityResults.Values)
            {
                _wifiReachableByIp[probe.Ip] = probe.Reachable;
                _wifiReachableSeenByIp[probe.Ip] = probe.SeenUtc;
            }

            foreach (var probe in portProbeResults)
            {
                var status = probe.Status;
                if (status is null)
                {
                    continue;
                }

                try
                {
                    var savedStaIp = FindSavedStaIp(status.Mac, status.Device, probe.Port);
                    var fallbackRole = FindSavedRole(status.Mac, status.Device);
                    var resolvedRole = NormalizeRoleForUi(PreferRole(status.Role ?? "unknown", fallbackRole), fallbackRole);
                    var heartbeatStatus = GetRecentHeartbeatStatus(status.Mac, status.Device, PreferStaIp(status.StaIp, savedStaIp), nowUtc);
                    var resolvedStaIp = PreferStaIp(heartbeatStatus?.StaIp, PreferStaIp(status.StaIp, savedStaIp));
                    var runtimeTracking = true;
                    var hasRecentRuntime = CanUseRoleRuntimeFallback(resolvedRole)
                        && TryGetRecentRuntimeTrackingState(resolvedRole, nowUtc, out runtimeTracking);
                    var wifiActive = hasRecentRuntime || IsUdpActive(resolvedStaIp) || (heartbeatStatus is not null && IsSerialStatusStreaming(heartbeatStatus));
                    var wifiReachable = wifiActive
                        || (heartbeatStatus is not null && IsSerialStatusWifiConnected(heartbeatStatus))
                        || GetReachabilityValue(reachabilityResults, resolvedStaIp);
                    var wifiConnected = IsSerialStatusWifiConnected(status)
                        || (heartbeatStatus is not null && IsSerialStatusWifiConnected(heartbeatStatus))
                        || wifiReachable;
                    var detailStatus = heartbeatStatus ?? status;
                    var detailMessage = BuildDeviceMessage(detailStatus, wifiConnected, wifiActive);
                    devices.Add(new DiscoveryDevice
                    {
                        Id = string.IsNullOrWhiteSpace(status.Mac) ? $"usb:{probe.Port}" : $"mac:{status.Mac}",
                        DisplayName = status.Device ?? $"openfinger-{probe.Port}",
                        SerialPort = probe.Port,
                        Mac = status.Mac ?? string.Empty,
                        StaIp = resolvedStaIp,
                        Role = resolvedRole,
                        State = status.State ?? "online",
                        Message = detailMessage,
                        UdpPort = status.UdpPort,
                        AdcMask = status.AdcMask,
                        BoardTarget = string.IsNullOrWhiteSpace(status.BoardTarget) ? string.Empty : FirmwareTargetCatalog.NormalizeTarget(status.BoardTarget),
                        FirmwareVersion = status.FirmwareVersion ?? string.Empty,
                        ReportHz = status.ReportHz,
                        ThumbPin = status.ThumbPin,
                        IndexPin = status.IndexPin,
                        MiddlePin = status.MiddlePin,
                        RingPin = status.RingPin,
                        PinkyPin = status.PinkyPin,
                        JoystickVrxPin = status.JoystickVrxPin,
                        JoystickVryPin = status.JoystickVryPin,
                        JoystickSwPin = status.JoystickSwPin,
                        BatteryAvailable = status.BatteryAvailable,
                        BatteryPercent = status.BatteryPercent,
                        BatteryMillivolts = status.BatteryMillivolts,
                        ChipTempC = status.ChipTempC,
                        PotOnly = status.PotOnly,
                        TrackingSwitchPin = status.TrackingSwitchPin,
                        TrackingSwitchMode = string.IsNullOrWhiteSpace(status.TrackingSwitchMode) ? "disabled" : status.TrackingSwitchMode!,
                        ButtonSystemPin = status.ButtonSystemPin,
                        ButtonAPin = status.ButtonAPin,
                        ButtonBPin = status.ButtonBPin,
                        BatteryChargePin = status.BatteryChargePin,
                        HapticPin = status.HapticPin,
                        ImuSdaList = status.ImuSdaList ?? "-1,-1,-1,-1,-1,-1",
                        ImuSclList = status.ImuSclList ?? "-1,-1,-1,-1,-1,-1",
                        BatteryChargingKnown = status.BatteryChargingKnown,
                        BatteryCharging = status.BatteryCharging,
                        TrackingEnabled = hasRecentRuntime ? runtimeTracking : status.TrackingEnabled ?? true,
                        WifiConnected = wifiConnected,
                        WifiActive = wifiActive,
                        UsbConnected = true,
                        Online = wifiConnected || wifiActive,
                        LastSeenUtc = DateTime.UtcNow
                    });
                }
                catch (Exception ex)
                {
                    if (ShouldLogSerialFailure(probe.Port, ex))
                    {
                        AppendLog($"Serial {probe.Port}: {ex.Message}");
                    }
                }
            }

            foreach (var saved in _config.Devices)
            {
                if (devices.Any(item => SamePhysical(item, saved)))
                {
                    continue;
                }

                var preferredRole = NormalizeRoleForUi(saved.SavedRole, saved.PreferredRole);
                var heartbeatStatus = GetRecentHeartbeatStatus(saved.Mac, saved.Name, saved.StaIp, nowUtc);
                var cachedStatus = heartbeatStatus ?? GetSavedDeviceCachedStatus(saved, nowUtc);
                var savedStaIp = PreferStaIp(cachedStatus?.StaIp, saved.StaIp);
                var runtimeTracking = true;
                var hasRecentRuntime = CanUseRoleRuntimeFallback(preferredRole)
                    && TryGetRecentRuntimeTrackingState(preferredRole, nowUtc, out runtimeTracking);
                var wifiActive = hasRecentRuntime || IsUdpActive(savedStaIp) || (heartbeatStatus is not null && IsSerialStatusStreaming(heartbeatStatus));
                var wifiConnected = wifiActive
                    || (cachedStatus is not null && IsSerialStatusWifiConnected(cachedStatus))
                    || GetReachabilityValue(reachabilityResults, savedStaIp);
                var usbConnected = !string.IsNullOrWhiteSpace(saved.SerialPort)
                    && availablePorts.Contains(saved.SerialPort, StringComparer.OrdinalIgnoreCase);
                // 只凭"曾经连上过 Wi-Fi"或"USB 还在枚举"都不能算在线：
                // 判据统一为"有没有实时数据"，这样断电后首页和设备页显示一致。
                var liveNow = wifiActive;
                var detailMessage = !liveNow
                    ? "设备离线（断电或未连接）"
                    : cachedStatus is not null
                        ? BuildDeviceMessage(cachedStatus, wifiConnected, wifiActive)
                        : wifiConnected
                            ? "已连接到 Wi-Fi，等待运行时数据"
                            : usbConnected
                                ? "USB 已连接，可写入配置"
                                : "已记录设备";

                devices.Add(new DiscoveryDevice
                {
                    Id = !string.IsNullOrWhiteSpace(saved.Mac) ? $"mac:{saved.Mac}" : $"saved:{saved.Name}",
                    DisplayName = string.IsNullOrWhiteSpace(saved.Name) ? "OpenFinger" : saved.Name,
                    SerialPort = saved.SerialPort,
                    Mac = saved.Mac,
                    StaIp = savedStaIp,
                    Role = NormalizeRoleForUi(PreferRole(cachedStatus?.Role ?? "unknown", preferredRole), preferredRole),
                    State = wifiActive ? "wifi_active" : wifiConnected ? "wifi_connected" : usbConnected ? "usb_connected" : "offline",
                    Message = detailMessage,
                    UdpPort = saved.UdpPort,
                    AdcMask = saved.AdcMask,
                    BoardTarget = !string.IsNullOrWhiteSpace(cachedStatus?.BoardTarget)
                        ? FirmwareTargetCatalog.NormalizeTarget(cachedStatus.BoardTarget)
                        : string.IsNullOrWhiteSpace(saved.BoardTarget)
                            ? string.Empty
                            : FirmwareTargetCatalog.NormalizeTarget(saved.BoardTarget),
                    FirmwareVersion = !string.IsNullOrWhiteSpace(cachedStatus?.FirmwareVersion) ? cachedStatus.FirmwareVersion! : saved.FirmwareVersion,
                    ReportHz = cachedStatus?.ReportHz > 0 ? cachedStatus.ReportHz : saved.ReportHz,
                    ThumbPin = cachedStatus?.ThumbPin >= 0 ? cachedStatus.ThumbPin : saved.ThumbPin,
                    IndexPin = cachedStatus?.IndexPin >= 0 ? cachedStatus.IndexPin : saved.IndexPin,
                    MiddlePin = cachedStatus?.MiddlePin >= 0 ? cachedStatus.MiddlePin : saved.MiddlePin,
                    RingPin = cachedStatus?.RingPin >= 0 ? cachedStatus.RingPin : saved.RingPin,
                    PinkyPin = cachedStatus?.PinkyPin >= 0 ? cachedStatus.PinkyPin : saved.PinkyPin,
                    JoystickVrxPin = cachedStatus?.JoystickVrxPin >= 0 ? cachedStatus.JoystickVrxPin : saved.JoystickVrxPin,
                    JoystickVryPin = cachedStatus?.JoystickVryPin >= 0 ? cachedStatus.JoystickVryPin : saved.JoystickVryPin,
                    JoystickSwPin = cachedStatus?.JoystickSwPin >= 0 ? cachedStatus.JoystickSwPin : saved.JoystickSwPin,
                    BatteryAvailable = cachedStatus?.BatteryAvailable ?? false,
                    BatteryPercent = cachedStatus?.BatteryPercent ?? -1,
                    BatteryMillivolts = cachedStatus?.BatteryMillivolts ?? -1,
                        ChipTempC = cachedStatus?.ChipTempC ?? int.MinValue,
                        PotOnly = cachedStatus?.PotOnly,
                        TrackingSwitchPin = cachedStatus?.TrackingSwitchPin ?? -1,
                        TrackingSwitchMode = string.IsNullOrWhiteSpace(cachedStatus?.TrackingSwitchMode) ? "disabled" : cachedStatus!.TrackingSwitchMode!,
                        ButtonSystemPin = cachedStatus?.ButtonSystemPin ?? -1,
                        ButtonAPin = cachedStatus?.ButtonAPin ?? -1,
                        ButtonBPin = cachedStatus?.ButtonBPin ?? -1,
                        BatteryChargePin = cachedStatus?.BatteryChargePin ?? -1,
                        HapticPin = cachedStatus?.HapticPin ?? -1,
                        ImuSdaList = cachedStatus?.ImuSdaList ?? "-1,-1,-1,-1,-1,-1",
                        ImuSclList = cachedStatus?.ImuSclList ?? "-1,-1,-1,-1,-1,-1",
                    BatteryChargingKnown = cachedStatus?.BatteryChargingKnown ?? false,
                    BatteryCharging = cachedStatus?.BatteryCharging ?? false,
                    TrackingEnabled = hasRecentRuntime ? runtimeTracking : cachedStatus?.TrackingEnabled ?? true,
                    WifiConnected = wifiConnected,
                    WifiActive = wifiActive,
                    UsbConnected = usbConnected,
                    Online = wifiActive,
                    LastSeenUtc = ResolveSavedDeviceLastSeenUtc(saved.SerialPort, savedStaIp, saved.Mac, saved.Name, preferredRole, nowUtc)
                });
            }

            foreach (var heartbeat in GetRecentHeartbeats(nowUtc))
            {
                if (devices.Any(item => SamePhysical(item, heartbeat)))
                {
                    continue;
                }

                var heartbeatIp = PreferStaIp(heartbeat.Status.StaIp, heartbeat.SourceIp);
                var resolvedRole = NormalizeRoleForUi(heartbeat.Status.Role, FindSavedRole(heartbeat.Status.Mac, heartbeat.Status.Device));
                var runtimeTracking = true;
                var hasRecentRuntime = CanUseRoleRuntimeFallback(resolvedRole)
                    && TryGetRecentRuntimeTrackingState(resolvedRole, nowUtc, out runtimeTracking);
                var wifiActive = hasRecentRuntime || IsUdpActive(heartbeatIp) || IsSerialStatusStreaming(heartbeat.Status);
                var wifiConnected = wifiActive || IsSerialStatusWifiConnected(heartbeat.Status);
                devices.Add(new DiscoveryDevice
                {
                    Id = !string.IsNullOrWhiteSpace(heartbeat.Status.Mac) ? $"mac:{heartbeat.Status.Mac}" : $"ip:{heartbeatIp}",
                    DisplayName = string.IsNullOrWhiteSpace(heartbeat.Status.Device) ? "OpenFinger" : heartbeat.Status.Device!,
                    SerialPort = string.Empty,
                    Mac = heartbeat.Status.Mac ?? string.Empty,
                    StaIp = heartbeatIp,
                    Role = resolvedRole,
                    State = wifiActive ? "wifi_active" : wifiConnected ? "wifi_connected" : "offline",
                    Message = BuildDeviceMessage(heartbeat.Status, wifiConnected, wifiActive),
                    UdpPort = heartbeat.Status.UdpPort,
                    AdcMask = heartbeat.Status.AdcMask,
                    BoardTarget = string.IsNullOrWhiteSpace(heartbeat.Status.BoardTarget) ? string.Empty : FirmwareTargetCatalog.NormalizeTarget(heartbeat.Status.BoardTarget),
                    FirmwareVersion = heartbeat.Status.FirmwareVersion ?? string.Empty,
                    ReportHz = heartbeat.Status.ReportHz,
                    ThumbPin = heartbeat.Status.ThumbPin,
                    IndexPin = heartbeat.Status.IndexPin,
                    MiddlePin = heartbeat.Status.MiddlePin,
                    RingPin = heartbeat.Status.RingPin,
                    PinkyPin = heartbeat.Status.PinkyPin,
                    JoystickVrxPin = heartbeat.Status.JoystickVrxPin,
                    JoystickVryPin = heartbeat.Status.JoystickVryPin,
                    JoystickSwPin = heartbeat.Status.JoystickSwPin,
                    BatteryAvailable = heartbeat.Status.BatteryAvailable,
                    BatteryPercent = heartbeat.Status.BatteryPercent,
                    BatteryMillivolts = heartbeat.Status.BatteryMillivolts,
                        ChipTempC = heartbeat.Status.ChipTempC,
                        PotOnly = heartbeat.Status.PotOnly,
                        TrackingSwitchPin = heartbeat.Status.TrackingSwitchPin,
                        TrackingSwitchMode = string.IsNullOrWhiteSpace(heartbeat.Status.TrackingSwitchMode) ? "disabled" : heartbeat.Status.TrackingSwitchMode!,
                        ButtonSystemPin = heartbeat.Status.ButtonSystemPin,
                        ButtonAPin = heartbeat.Status.ButtonAPin,
                        ButtonBPin = heartbeat.Status.ButtonBPin,
                        BatteryChargePin = heartbeat.Status.BatteryChargePin,
                        HapticPin = heartbeat.Status.HapticPin,
                        ImuSdaList = heartbeat.Status.ImuSdaList ?? "-1,-1,-1,-1,-1,-1",
                        ImuSclList = heartbeat.Status.ImuSclList ?? "-1,-1,-1,-1,-1,-1",
                    BatteryChargingKnown = heartbeat.Status.BatteryChargingKnown,
                    BatteryCharging = heartbeat.Status.BatteryCharging,
                    TrackingEnabled = hasRecentRuntime ? runtimeTracking : heartbeat.Status.TrackingEnabled ?? true,
                    WifiConnected = wifiConnected,
                    WifiActive = wifiActive,
                    UsbConnected = false,
                    Online = wifiConnected || wifiActive,
                    LastSeenUtc = heartbeat.SeenUtc
                });
            }

            var mergedDevices = MergeDevices(devices);
            EnrichDevicesFromRecentHeartbeat(mergedDevices, nowUtc);

            foreach (var item in mergedDevices)
            {
                if (item.Online)
                {
                    _sessionConnectedDeviceKeys.Add(BuildSessionDeviceKey(item.Mac, item.Id));
                }
            }

            var ordered = mergedDevices
                .OrderByDescending(item => item.Online)
                .ThenByDescending(item => item.WifiActive)
                .ThenByDescending(item => item.UsbConnected)
                .ThenBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var deviceSnapshots = ordered.Select(CreateDeviceVm).ToList();

            _suppressSelectedDeviceEvents = true;
            try
            {
                SyncDeviceCollection(deviceSnapshots);

                _vm.SelectedDevice = ResolveSelectedDeviceAfterRefresh(selectedId, selectedDevice) ?? _vm.Devices.FirstOrDefault();
            }
            finally
            {
                _suppressSelectedDeviceEvents = false;
            }

            ApplySelectedDeviceState();

            UpdateFirmwarePortOptions(availablePorts);
            if (!hasRecentRuntimeData)
            {
                RefreshDisplayedBends();
                PublishRuntimeFrame();
            }

            if (!_deviceActionBusy && !_firmwareBusy && DateTime.UtcNow >= _statusLinePinnedUntilUtc)
            {
                var wifiCount = ordered.Count(item => item.WifiConnected);
                var streamingCount = ordered.Count(item => item.WifiActive);
                _vm.StatusLine = $"设备 {ordered.Count} 台 | 串口 {availablePorts.Count} 个 | Wi-Fi 已连接 {wifiCount} 台 | 运行时在线 {streamingCount} 台";
            }

            NotifyDeviceSummaryChanged();

            _lastFullDeviceRefreshUtc = nowUtc;
        }
        finally
        {
            _refreshDevicesBusy = false;
            RefreshUiFromState();
        }
    }

    private DeviceVm CreateDeviceVm(DiscoveryDevice device)
    {
        var fingerModuleCount = CountFingerModules(device.ThumbPin, device.IndexPin, device.MiddlePin, device.RingPin, device.PinkyPin);
        return new DeviceVm
        {
            Id = device.Id,
            DisplayName = device.DisplayName,
            Transport = device.Transport,
            SerialPort = device.SerialPort,
            Mac = device.Mac,
            StaIp = device.StaIp,
            Role = device.Role,
            Status = BuildStatusLabel(device),
            Detail = BuildDetailText(device),
            WifiStatus = device.WifiActive ? "Wi-Fi 在线" : "Wi-Fi 离线",
            UsbStatus = device.UsbConnected
                ? $"USB 已连接{(string.IsNullOrWhiteSpace(device.SerialPort) ? string.Empty : $" ({device.SerialPort})")}"
                : "USB 未连接",
            Online = device.Online,
            IsUsbPreferred = device.UsbPreferred,
            UdpPort = device.UdpPort,
            AdcMask = device.AdcMask,
            BoardTarget = string.IsNullOrWhiteSpace(device.BoardTarget) ? "未识别" : FirmwareTargetCatalog.Get(device.BoardTarget).Label,
            FirmwareVersion = device.FirmwareVersion,
            ReportHz = device.ReportHz,
            ThumbPin = device.ThumbPin,
            IndexPin = device.IndexPin,
            MiddlePin = device.MiddlePin,
            RingPin = device.RingPin,
            PinkyPin = device.PinkyPin,
            JoystickVrxPin = device.JoystickVrxPin,
            JoystickVryPin = device.JoystickVryPin,
            JoystickSwPin = device.JoystickSwPin,
            FingerModuleCount = fingerModuleCount,
            FingerModuleSummary = fingerModuleCount > 0 ? $"{fingerModuleCount} 个可用手指模块" : "模块数未知",
            JoystickConnectionText = BuildDeviceJoystickSummary(device),
            BatteryAvailable = device.BatteryAvailable,
            BatteryPercent = device.BatteryPercent,
            BatteryMillivolts = device.BatteryMillivolts,
            ChipTempC = device.ChipTempC,
        PotOnly = device.PotOnly,
        TrackingSwitchPin = device.TrackingSwitchPin,
        TrackingSwitchMode = device.TrackingSwitchMode,
        ButtonSystemPin = device.ButtonSystemPin,
        ButtonAPin = device.ButtonAPin,
        ButtonBPin = device.ButtonBPin,
        BatteryAdcPin = device.BatteryAdcPin,
        BatteryChargePin = device.BatteryChargePin,
        HapticPin = device.HapticPin,
        ImuSdaList = device.ImuSdaList,
        ImuSclList = device.ImuSclList,
            BatteryChargingKnown = device.BatteryChargingKnown,
            BatteryCharging = device.BatteryCharging,
            BatterySummary = BuildBatterySummary(device.BatteryAvailable, device.BatteryPercent, device.BatteryChargingKnown, device.BatteryCharging),
            BatteryVoltageText = BuildBatteryVoltageText(device.BatteryAvailable, device.BatteryMillivolts),
            ChipTempText = device.Online ? BuildChipTempText(ResolveChipTemp(device)) : "--",
            CalibrationState = ResolveCalibrationStateForRole(device.Role),
            LastSeenTransport = ResolveLastSeenTransport(device),
            LastSeenText = BuildLastSeenText(device)
        };
    }

    private void SyncDeviceCollection(IReadOnlyList<DeviceVm> snapshots)
    {
        ApplyPendingRoleOverride(snapshots);

        var sameShape = _vm.Devices.Count == snapshots.Count;
        if (sameShape)
        {
            for (var index = 0; index < snapshots.Count; index++)
            {
                if (!string.Equals(_vm.Devices[index].Id, snapshots[index].Id, StringComparison.OrdinalIgnoreCase))
                {
                    sameShape = false;
                    break;
                }
            }
        }

        if (!sameShape)
        {
            // 按 Id 复用已有实例：Clear() + Add() 会让 ListBox 重新生成卡片容器，
            // 卡片里的角色下拉框跟着重建，会误发一次"选择已变"。
            var existingById = _vm.Devices.ToDictionary(item => item.Id, StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < snapshots.Count; index++)
            {
                var snapshot = snapshots[index];
                if (existingById.TryGetValue(snapshot.Id, out var reusable))
                {
                    ApplyDeviceSnapshot(reusable, snapshot);
                    var currentIndex = _vm.Devices.IndexOf(reusable);
                    if (currentIndex != index)
                    {
                        _vm.Devices.Move(currentIndex, index);
                    }

                    continue;
                }

                _vm.Devices.Insert(index, snapshot);
            }

            // 去掉已经不存在的设备（从尾部往前删，避免索引错位）
            var liveIds = snapshots.Select(item => item.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            for (var index = _vm.Devices.Count - 1; index >= 0; index--)
            {
                if (!liveIds.Contains(_vm.Devices[index].Id))
                {
                    _vm.Devices.RemoveAt(index);
                }
            }

            return;
        }

        for (var index = 0; index < snapshots.Count; index++)
        {
            ApplyDeviceSnapshot(_vm.Devices[index], snapshots[index]);
        }
    }

    private static void ApplyDeviceSnapshot(DeviceVm target, DeviceVm snapshot)
    {
        target.DisplayName = snapshot.DisplayName;
        target.Transport = snapshot.Transport;
        target.SerialPort = snapshot.SerialPort;
        target.Mac = snapshot.Mac;
        target.StaIp = snapshot.StaIp;
        // 只有角色真的变了才赋值：每 3 秒一次的刷新会把同一个值反复写回控件，
        // ComboBox 会因此补发 SelectionChanged，导致"角色被重新提交"的假动作。
        var nextRole = NormalizeRoleForUi(snapshot.Role, target.Role);
        if (!string.Equals(target.Role, nextRole, StringComparison.OrdinalIgnoreCase))
        {
            target.Role = nextRole;
        }
        target.Status = snapshot.Status;
        target.Detail = snapshot.Detail;
        target.WifiStatus = snapshot.WifiStatus;
        target.UsbStatus = snapshot.UsbStatus;
        target.Online = snapshot.Online;
        target.IsUsbPreferred = snapshot.IsUsbPreferred;
        target.UdpPort = snapshot.UdpPort;
        target.AdcMask = snapshot.AdcMask;
        target.BoardTarget = snapshot.BoardTarget;
        target.FirmwareVersion = snapshot.FirmwareVersion;
        target.ReportHz = snapshot.ReportHz;
        target.ThumbPin = snapshot.ThumbPin;
        target.IndexPin = snapshot.IndexPin;
        target.MiddlePin = snapshot.MiddlePin;
        target.RingPin = snapshot.RingPin;
        target.PinkyPin = snapshot.PinkyPin;
        target.JoystickVrxPin = snapshot.JoystickVrxPin;
        target.JoystickVryPin = snapshot.JoystickVryPin;
        target.JoystickSwPin = snapshot.JoystickSwPin;
        target.FingerModuleCount = snapshot.FingerModuleCount;
        target.FingerModuleSummary = snapshot.FingerModuleSummary;
        target.JoystickConnectionText = snapshot.JoystickConnectionText;
        target.BatteryAvailable = snapshot.BatteryAvailable;
        target.BatteryPercent = snapshot.BatteryPercent;
        target.BatteryMillivolts = snapshot.BatteryMillivolts;
        target.ChipTempC = snapshot.ChipTempC;
        target.PotOnly = snapshot.PotOnly;
        target.TrackingSwitchPin = snapshot.TrackingSwitchPin;
        target.TrackingSwitchMode = snapshot.TrackingSwitchMode;
        target.ButtonSystemPin = snapshot.ButtonSystemPin;
        target.ButtonAPin = snapshot.ButtonAPin;
        target.ButtonBPin = snapshot.ButtonBPin;
        target.BatteryAdcPin = snapshot.BatteryAdcPin;
        target.BatteryChargePin = snapshot.BatteryChargePin;
        target.HapticPin = snapshot.HapticPin;
        target.ImuSdaList = snapshot.ImuSdaList;
        target.ImuSclList = snapshot.ImuSclList;
        target.BatteryChargingKnown = snapshot.BatteryChargingKnown;
        target.BatteryCharging = snapshot.BatteryCharging;
        target.BatterySummary = snapshot.BatterySummary;
        target.BatteryVoltageText = snapshot.BatteryVoltageText;
        target.ChipTempText = snapshot.ChipTempText;
        target.CalibrationState = snapshot.CalibrationState;
        target.LastSeenTransport = snapshot.LastSeenTransport;
        target.LastSeenText = snapshot.LastSeenText;
    }

    private string BuildDeviceJoystickSummary(DiscoveryDevice device)
    {
        var configured = device.JoystickVrxPin >= 0 || device.JoystickVryPin >= 0 || device.JoystickSwPin >= 0;
        if (!configured)
        {
            return "未连接摇杆";
        }

        if (CanUseRoleRuntimeFallback(device.Role)
            && TryGetRecentRuntimeJoystickState(device.Role, DateTime.UtcNow, out var hasLiveInput)
            && hasLiveInput)
        {
            return "摇杆在线";
        }

        return "已配置摇杆";
    }

    private static string BuildBatterySummary(bool available, int percent, bool chargingKnown, bool charging)
    {
        if (!available || percent < 0)
        {
            return "未接入电量检测";
        }

        if (chargingKnown)
        {
            return charging ? $"{percent}% · 充电中" : $"{percent}% · 未充电";
        }

        return $"{percent}%";
    }

    /// <summary>优先用本次上报的温度；缺失时沿用该设备上次的有效值（避免闪成 --）。</summary>
    private int ResolveChipTemp(DiscoveryDevice device)
    {
        var key = string.IsNullOrWhiteSpace(device.Mac) ? device.Id : device.Mac;
        if (device.ChipTempC != int.MinValue && device.ChipTempC > 0)
        {
            _lastChipTempById[key] = device.ChipTempC;
            return device.ChipTempC;
        }

        if (_lastChipTempById.TryGetValue(key, out var cached))
        {
            return cached;
        }

        // 兜底：10 秒内任何路径收到的温度都可用（Wi-Fi 在线时主要靠这条）
        if (_lastChipTempOverall > 0 && (DateTime.UtcNow - _lastChipTempUtc).TotalSeconds <= 10)
        {
            return _lastChipTempOverall;
        }

        return int.MinValue;
    }

    private static string BuildChipTempText(int chipTempC)
    {
        return chipTempC == int.MinValue || chipTempC <= 0 ? "--" : $"{chipTempC} °C";
    }

    private static string BuildBatteryVoltageText(bool available, int millivolts)
    {
        if (!available || millivolts <= 0)
        {
            return "--";
        }

        return $"{millivolts / 1000.0:0.00} V";
    }

    private static int CountFingerModules(params int[] pins)
    {
        return pins.Where(pin => pin >= 0).Distinct().Count();
    }

    internal async Task RefreshPortsAsync(bool ignoreFirmwareBusy = false)
    {
        if (_firmwareBusy && !ignoreFirmwareBusy)
        {
            return;
        }

        var availablePorts = await GetAvailablePortsSnapshotAsync(DateTime.UtcNow, forceRefresh: true);
        UpdateFirmwarePortOptions(availablePorts);
        RefreshUiFromState();
    }

    private void UpdateFirmwarePortOptions(IReadOnlyList<string> availablePorts)
    {
        var nowUtc = DateTime.UtcNow;
        var currentSet = new HashSet<string>(availablePorts, StringComparer.OrdinalIgnoreCase);

        if (!_firmwarePortsInitialized)
        {
            _knownFirmwarePorts.Clear();
            foreach (var port in availablePorts)
            {
                _knownFirmwarePorts.Add(port);
            }

            _firmwarePortsInitialized = true;
        }
        else
        {
            foreach (var newPort in currentSet.Except(_knownFirmwarePorts, StringComparer.OrdinalIgnoreCase))
            {
                _firmwarePortArrivedUtc[newPort] = nowUtc;
            }

            foreach (var removedPort in _knownFirmwarePorts.Except(currentSet, StringComparer.OrdinalIgnoreCase).ToList())
            {
                _firmwarePortArrivedUtc.Remove(removedPort);
            }

            _knownFirmwarePorts.Clear();
            foreach (var port in availablePorts)
            {
                _knownFirmwarePorts.Add(port);
            }
        }

        foreach (var expired in _firmwarePortArrivedUtc
                     .Where(item => (nowUtc - item.Value) > TimeSpan.FromSeconds(30))
                     .Select(item => item.Key)
                     .ToList())
        {
            _firmwarePortArrivedUtc.Remove(expired);
        }

        var previousPort = _vm.FirmwarePort;
        var preferredPort = _vm.SelectedDevice?.SerialPort;

        var matched = FirmwarePortInventoryMatches(availablePorts);
        if (matched && !_firmwarePortAutoEmpty)
        {
            RefreshFirmwarePortAgeLabels();
            return;
        }

        if (matched)
        {
            // 列表没变，但「自动模式下为空」的提示状态可能要更新
            RebuildFirmwarePortList(availablePorts, nowUtc);
            NotifyFirmwarePortAvailability();
            return;
        }

        RebuildFirmwarePortList(availablePorts, nowUtc);
        NotifyFirmwarePortAvailability();

        if (ContainsFirmwarePort(previousPort))
        {
            _vm.FirmwarePort = previousPort;
        }
        else if (!string.IsNullOrWhiteSpace(preferredPort) && ContainsFirmwarePort(preferredPort))
        {
            _vm.FirmwarePort = preferredPort;
        }
        else if (availablePorts.Count == 1)
        {
            _vm.FirmwarePort = availablePorts[0];
        }
        else if (!string.IsNullOrWhiteSpace(previousPort))
        {
            _vm.FirmwarePort = string.Empty;
        }
    }

    /// <summary>
    /// 切换「只显示 ESP」/「显示全部串口」，并立刻重建下拉。
    /// 切换后原来选中的串口如果不在新列表里，会被清空（避免选中的口看不见）。
    /// </summary>
    /// <summary>串口下拉底部的模式切换项被点击（未改变选中值，切换后下拉自然收起）。</summary>
    private void OnPortModeSwitchRequested(object? sender, EventArgs e)
    {
        ToggleFirmwarePortShowAll();
    }

    private void ToggleFirmwarePortShowAll()
    {
        var previousPort = _vm.FirmwarePort;
        _vm.FirmwarePortShowAll = !_vm.FirmwarePortShowAll;

        // 只重建列表本身。这里刻意不做 UI 全量刷新：
        // 刷新会带动串口探测和设备轮询，打断正在展开的下拉。
        RebuildFirmwarePortList(_cachedAvailablePorts, DateTime.UtcNow);

        // 原来选中的口如果在新列表里没有了，才清空选择
        if (!ContainsFirmwarePort(previousPort) && !string.IsNullOrWhiteSpace(previousPort))
        {
            _vm.FirmwarePort = string.Empty;
        }

        // 状态栏直接赋值：SetPinnedStatusLine 内部会 RefreshUiFromState()
        _vm.StatusLine = _vm.FirmwarePortShowAll
            ? "已切换为显示全部串口。"
            : "已切换为自动显示ESP相关串口。";
        _statusLinePinnedUntilUtc = DateTime.UtcNow.AddSeconds(4);
    }

    /// <summary>下拉底部「手动选择 / 自动选择」切换项的哨兵值，永远不会被当成真实串口。</summary>
    internal const string PortModeSwitchValue = "__port_mode_switch__";

    /// <summary>
    /// 切换行常驻同一个对象：下拉展开期间只改它的文案，不重建容器，
    /// 否则弹层里的这一行会被销毁重建，看起来就是"闪一下"。
    /// </summary>
    private readonly FirmwarePortOption _portModeSwitchOption = new()
    {
        Value = PortModeSwitchValue,
        IsModeSwitch = true
    };

    /// <summary>
    /// 重建刷写串口下拉：自动选择模式下只列 ESP 相关串口（按 USB VID 白名单判断），
    /// 手动选择模式下列出全部；末尾始终追加一项用于切换模式。
    /// </summary>
    private void RebuildFirmwarePortList(IReadOnlyList<string> availablePorts, DateTime nowUtc)
    {
        var showAll = _vm.FirmwarePortShowAll;

        // 查询 VID 前先刷新一次（内部有 5 秒缓存，重复调用代价很小）
        Core.SerialPortIdentity.RefreshIfStale();

        var visible = availablePorts
            .Where(port => showAll || Core.SerialPortIdentity.IsEspPort(port))
            .ToList();

        _portModeSwitchOption.Label = showAll ? "自动显示ESP相关串口" : "显示全部串口";

        // 原地增量同步：下拉可能正展开着，Clear() 会让弹层里的项全部重建。
        // 先删掉不再可见的项（保留切换行），再补齐新项。
        for (var index = _vm.FirmwarePorts.Count - 1; index >= 0; index--)
        {
            var option = _vm.FirmwarePorts[index];
            if (ReferenceEquals(option, _portModeSwitchOption))
            {
                continue;
            }

            if (!visible.Contains(option.Value, StringComparer.OrdinalIgnoreCase))
            {
                _vm.FirmwarePorts.RemoveAt(index);
            }
        }

        for (var index = 0; index < visible.Count; index++)
        {
            var port = visible[index];
            var existing = _vm.FirmwarePorts.FirstOrDefault(item =>
                !item.IsModeSwitch && string.Equals(item.Value, port, StringComparison.OrdinalIgnoreCase));

            if (existing is not null)
            {
                existing.Label = BuildFirmwarePortLabel(port, nowUtc);
                continue;
            }

            _vm.FirmwarePorts.Insert(index, new FirmwarePortOption
            {
                Value = port,
                Label = BuildFirmwarePortLabel(port, nowUtc)
            });
        }

        // 切换行始终在最后
        if (_vm.FirmwarePorts.Contains(_portModeSwitchOption))
        {
            _vm.FirmwarePorts.Remove(_portModeSwitchOption);
        }

        _vm.FirmwarePorts.Add(_portModeSwitchOption);

        // 自动模式下如果一个 ESP 口都没有，把提示写清楚，避免用户以为串口列表坏了
        _firmwarePortAutoEmpty = !showAll && visible.Count == 0 && availablePorts.Count > 0;
    }

    /// <summary>自动模式下列表为空时，在状态栏提示用户去下拉底部切「手动选择」。</summary>
    private void NotifyFirmwarePortAvailability()
    {
        if (!_firmwarePortAutoEmpty)
        {
            return;
        }

        SetPinnedStatusLine("未检测到ESP相关串口：请点下拉列表底部的「显示全部串口」。", 6);
    }

    /// <summary>自动模式下没检测到任何 ESP 串口（界面上会给出提示）。</summary>
    private bool _firmwarePortAutoEmpty;

    /// <summary>把 VID 翻译成下拉标签的补充说明，例如 "COM5（Espressif）"。</summary>
    private string BuildPortVendorSuffix(string port)
    {
        var vendor = Core.SerialPortIdentity.GetVendorLabel(port);
        return string.IsNullOrWhiteSpace(vendor) ? string.Empty : $"（{vendor}）";
    }

    private bool FirmwarePortInventoryMatches(IReadOnlyList<string> availablePorts)
    {
        var realOptions = _vm.FirmwarePorts.Where(item => !item.IsModeSwitch).ToList();
        if (realOptions.Count != availablePorts.Count)
        {
            return false;
        }

        for (var index = 0; index < availablePorts.Count; index++)
        {
            if (!string.Equals(realOptions[index].Value, availablePorts[index], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private void RefreshFirmwarePortAgeLabels()
    {
        if (_vm.FirmwarePorts.Count == 0)
        {
            return;
        }

        var nowUtc = DateTime.UtcNow;
        foreach (var option in _vm.FirmwarePorts)
        {
            if (option.IsModeSwitch)
            {
                continue;
            }

            var nextLabel = BuildFirmwarePortLabel(option.Value, nowUtc);
            if (!string.Equals(option.Label, nextLabel, StringComparison.Ordinal))
            {
                option.Label = nextLabel;
            }
        }
    }

    private string BuildFirmwarePortLabel(string port, DateTime nowUtc)
    {
        var vendor = BuildPortVendorSuffix(port);

        if (_firmwarePortArrivedUtc.TryGetValue(port, out var arrivedUtc))
        {
            var seconds = (int)Math.Floor((nowUtc - arrivedUtc).TotalSeconds);
            if (seconds <= 30)
            {
                return $"{port}{vendor}（{Math.Max(1, seconds)}秒前接入）";
            }
        }

        return $"{port}{vendor}";
    }

    private bool ContainsFirmwarePort(string? port)
    {
        return !string.IsNullOrWhiteSpace(port)
            && !string.Equals(port, PortModeSwitchValue, StringComparison.Ordinal)
            && _vm.FirmwarePorts.Any(item =>
                !item.IsModeSwitch && string.Equals(item.Value, port, StringComparison.OrdinalIgnoreCase));
    }

    private void LoadFirmwareSettingsIntoVm()
    {
        _vm.FirmwareTarget = FirmwareTargetCatalog.NormalizeTarget(_config.Firmware.Target);
        SetFirmwareReportRateSilently(_config.Firmware.ReportRateHz, markUserOverride: _config.Firmware.ReportRateHz > 0);
        _vm.FirmwareVersionTag = _config.Firmware.VersionTag;
        _vm.FirmwareThumbPin = _config.Firmware.ThumbPin;
        _vm.FirmwareIndexPin = _config.Firmware.IndexPin;
        _vm.FirmwareMiddlePin = _config.Firmware.MiddlePin;
        _vm.FirmwareRingPin = _config.Firmware.RingPin;
        _vm.FirmwarePinkyPin = _config.Firmware.PinkyPin;
        _vm.FirmwareTrackingSwitchPin = _config.Firmware.TrackingSwitchPin;
        _vm.FirmwareTrackingSwitchMode = _config.Firmware.TrackingSwitchMode;
        _vm.FirmwareJoystickVrxPin = _config.Firmware.JoystickVrxPin;
        _vm.FirmwareJoystickVryPin = _config.Firmware.JoystickVryPin;
        _vm.FirmwareJoystickSwPin = _config.Firmware.JoystickSwPin;
        _vm.FirmwareBatteryAdcPin = _config.Firmware.BatteryAdcPin;
        _vm.FirmwareBatteryChargePin = _config.Firmware.BatteryChargePin;
        _vm.FirmwareImuSdaList = string.IsNullOrWhiteSpace(_config.Firmware.ImuSdaList) ? "-1,-1,-1,-1,-1,-1" : _config.Firmware.ImuSdaList;
        _vm.FirmwareImuSclList = string.IsNullOrWhiteSpace(_config.Firmware.ImuSclList) ? "-1,-1,-1,-1,-1,-1" : _config.Firmware.ImuSclList;
        _vm.FirmwareImuHz = _config.Firmware.ImuHz is 30 or 50 or 100 or 200 ? _config.Firmware.ImuHz : 50;
        _vm.FirmwareImuMap = string.IsNullOrWhiteSpace(_config.Firmware.ImuMap) ? "x,y,z" : _config.Firmware.ImuMap;
        _vm.FirmwareImuMapList = string.IsNullOrWhiteSpace(_config.Firmware.ImuMapList)
            ? _vm.FirmwareImuMap
            : _config.Firmware.ImuMapList;
        RefreshFirmwareTargetOptions(normalizeSelection: true);
    }

    private void RefreshFirmwareTargetOptions(bool normalizeSelection)
    {
        var definition = FirmwareTargetCatalog.Get(_vm.FirmwareTarget);

        _vm.FirmwareAdcPinOptions.Clear();
        foreach (var pin in definition.AdcPins)
        {
            _vm.FirmwareAdcPinOptions.Add(new FirmwarePinOption { Value = pin, Label = $"GPIO{pin}" });
        }

        _vm.FirmwareSwitchPinOptions.Clear();
        foreach (var pin in definition.TrackingSwitchPins)
        {
            _vm.FirmwareSwitchPinOptions.Add(new FirmwarePinOption { Value = pin, Label = pin < 0 ? "不使用追踪开关" : $"GPIO{pin}" });
        }

        _vm.FirmwareOptionalAdcPinOptions.Clear();
        _vm.FirmwareOptionalAdcPinOptions.Add(new FirmwarePinOption { Value = -1, Label = "不使用摇杆轴" });

        // 电池检测也要跟着板型重建；原来漏了 Clear()，换板型后列表会越来越长。
        _vm.FirmwareBatteryAdcPinOptions.Clear();
        _vm.FirmwareBatteryAdcPinOptions.Add(new FirmwarePinOption { Value = -1, Label = "不使用电池检测" });

        foreach (var pin in definition.AdcPins)
        {
            _vm.FirmwareOptionalAdcPinOptions.Add(new FirmwarePinOption { Value = pin, Label = $"GPIO{pin}" });
            _vm.FirmwareBatteryAdcPinOptions.Add(new FirmwarePinOption { Value = pin, Label = $"GPIO{pin}" });
        }

        _vm.FirmwareOptionalSwitchPinOptions.Clear();
        _vm.FirmwareOptionalSwitchPinOptions.Add(new FirmwarePinOption { Value = -1, Label = "不使用摇杆按键" });
        foreach (var pin in definition.TrackingSwitchPins.Where(pin => pin >= 0))
        {
            _vm.FirmwareOptionalSwitchPinOptions.Add(new FirmwarePinOption { Value = pin, Label = $"GPIO{pin}" });
        }

        // 三个独立按键：候选与其它开关类引脚一致（含 GPIO11/12/13 / 48），-1 表示“不使用按键”。
        _vm.FirmwareButtonPinOptions.Clear();
        _vm.FirmwareButtonPinOptions.Add(new FirmwarePinOption { Value = -1, Label = "不使用按键" });
        foreach (var pin in definition.TrackingSwitchPins.Where(pin => pin >= 0))
        {
            _vm.FirmwareButtonPinOptions.Add(new FirmwarePinOption { Value = pin, Label = $"GPIO{pin}" });
        }

        if (!normalizeSelection)
        {
            return;
        }

        var defaults = FirmwareTargetCatalog.CreateDefaultConfig(definition.Value);
        var adcPins = new[] { _vm.FirmwareThumbPin, _vm.FirmwareIndexPin, _vm.FirmwareMiddlePin, _vm.FirmwareRingPin, _vm.FirmwarePinkyPin };
        if (adcPins.Any(pin => !FirmwareTargetCatalog.IsValidAdcPin(definition.Value, pin)))
        {
            _vm.FirmwareThumbPin = defaults.ThumbPin;
            _vm.FirmwareIndexPin = defaults.IndexPin;
            _vm.FirmwareMiddlePin = defaults.MiddlePin;
            _vm.FirmwareRingPin = defaults.RingPin;
            _vm.FirmwarePinkyPin = defaults.PinkyPin;
        }

        if (!FirmwareTargetCatalog.IsValidTrackingSwitchPin(definition.Value, _vm.FirmwareTrackingSwitchPin))
        {
            _vm.FirmwareTrackingSwitchPin = defaults.TrackingSwitchPin;
        }

        if (!FirmwareTargetCatalog.IsValidOptionalAdcPin(definition.Value, _vm.FirmwareJoystickVrxPin))
        {
            _vm.FirmwareJoystickVrxPin = defaults.JoystickVrxPin;
        }

        if (!FirmwareTargetCatalog.IsValidOptionalAdcPin(definition.Value, _vm.FirmwareJoystickVryPin))
        {
            _vm.FirmwareJoystickVryPin = defaults.JoystickVryPin;
        }

        if (!FirmwareTargetCatalog.IsValidOptionalSwitchPin(definition.Value, _vm.FirmwareJoystickSwPin))
        {
            _vm.FirmwareJoystickSwPin = defaults.JoystickSwPin;
        }

        if (!FirmwareTargetCatalog.IsValidOptionalAdcPin(definition.Value, _vm.FirmwareBatteryAdcPin))
        {
            _vm.FirmwareBatteryAdcPin = defaults.BatteryAdcPin;
        }

        if (!FirmwareTargetCatalog.IsValidOptionalSwitchPin(definition.Value, _vm.FirmwareBatteryChargePin))
        {
            _vm.FirmwareBatteryChargePin = defaults.BatteryChargePin;
        }

        var usedAdcPins = new HashSet<int> { _vm.FirmwareThumbPin, _vm.FirmwareIndexPin, _vm.FirmwareMiddlePin, _vm.FirmwareRingPin, _vm.FirmwarePinkyPin };
        if (_vm.FirmwareTrackingSwitchPin >= 0 && usedAdcPins.Contains(_vm.FirmwareTrackingSwitchPin))
        {
            _vm.FirmwareTrackingSwitchPin = -1;
            _vm.FirmwareTrackingSwitchMode = "disabled";
        }

        if (_vm.FirmwareJoystickVrxPin >= 0 && usedAdcPins.Contains(_vm.FirmwareJoystickVrxPin))
        {
            _vm.FirmwareJoystickVrxPin = -1;
        }

        if (_vm.FirmwareJoystickVrxPin >= 0 && _vm.FirmwareJoystickVrxPin == _vm.FirmwareTrackingSwitchPin)
        {
            _vm.FirmwareJoystickVrxPin = -1;
        }

        if (_vm.FirmwareJoystickVryPin >= 0
            && (usedAdcPins.Contains(_vm.FirmwareJoystickVryPin)
                || _vm.FirmwareJoystickVryPin == _vm.FirmwareTrackingSwitchPin
                || _vm.FirmwareJoystickVryPin == _vm.FirmwareJoystickVrxPin))
        {
            _vm.FirmwareJoystickVryPin = -1;
        }

        if (_vm.FirmwareJoystickSwPin >= 0
            && (_vm.FirmwareJoystickSwPin == _vm.FirmwareTrackingSwitchPin
                || _vm.FirmwareJoystickSwPin == _vm.FirmwareJoystickVrxPin
                || _vm.FirmwareJoystickSwPin == _vm.FirmwareJoystickVryPin
                || usedAdcPins.Contains(_vm.FirmwareJoystickSwPin)))
        {
            _vm.FirmwareJoystickSwPin = -1;
        }

        if (_vm.FirmwareBatteryAdcPin >= 0
            && (usedAdcPins.Contains(_vm.FirmwareBatteryAdcPin)
                || _vm.FirmwareBatteryAdcPin == _vm.FirmwareJoystickVrxPin
                || _vm.FirmwareBatteryAdcPin == _vm.FirmwareJoystickVryPin))
        {
            _vm.FirmwareBatteryAdcPin = -1;
        }

        if (_vm.FirmwareBatteryChargePin >= 0
            && (_vm.FirmwareBatteryChargePin == _vm.FirmwareTrackingSwitchPin
                || _vm.FirmwareBatteryChargePin == _vm.FirmwareJoystickVrxPin
                || _vm.FirmwareBatteryChargePin == _vm.FirmwareJoystickVryPin
                || _vm.FirmwareBatteryChargePin == _vm.FirmwareJoystickSwPin
                || _vm.FirmwareBatteryChargePin == _vm.FirmwareBatteryAdcPin
                || usedAdcPins.Contains(_vm.FirmwareBatteryChargePin)))
        {
            _vm.FirmwareBatteryChargePin = -1;
        }

        if (!Esp32C3PinCatalog.IsValidTrackingSwitchMode(_vm.FirmwareTrackingSwitchMode))
        {
            _vm.FirmwareTrackingSwitchMode = defaults.TrackingSwitchMode;
        }

        if (_vm.FirmwareReportRateHz <= 0)
        {
            SetFirmwareReportRateSilently(definition.DefaultReportRateHz, markUserOverride: false);
        }
    }

    private void SetFirmwareReportRateSilently(int reportRateHz, bool markUserOverride)
    {
        var normalized = Math.Clamp(reportRateHz <= 0 ? 30 : reportRateHz, 10, 240);
        _suppressFirmwareReportRateEvents = true;
        try
        {
            _vm.FirmwareReportRateHz = normalized;
        }
        finally
        {
            _suppressFirmwareReportRateEvents = false;
        }

        _firmwareReportRateUserOverride = markUserOverride;
    }

    private void AttachFingerHandlers(string side, ObservableCollection<FingerRuntimeVm> fingers)
    {
        foreach (var finger in fingers)
        {
            var capturedFinger = finger;
            finger.PropertyChanged += (_, args) =>
            {
                if (_suppressFingerConfigSave || args.PropertyName != nameof(FingerRuntimeVm.Active))
                {
                    return;
                }

                SaveFingerEnabledState(side, capturedFinger);
            };
        }
    }

    private void SaveFingerEnabledState(string side, FingerRuntimeVm finger)
    {
        var hand = string.Equals(side, "left", StringComparison.OrdinalIgnoreCase) ? _config.Hands.Left : _config.Hands.Right;
        if (!hand.Fingers.TryGetValue(finger.Name, out var fingerConfig))
        {
            fingerConfig = new FingerConfig();
            hand.Fingers[finger.Name] = fingerConfig;
        }

        fingerConfig.Enabled = finger.Active;
        _configStore.Save(_config);
        PublishRuntimeFrame();
        SetPinnedStatusLine($"{(side == "left" ? "左手" : "右手")}{finger.DisplayName}{(finger.Active ? "已启用" : "已关闭")}。", 3);
    }

    private void ApplyFingerConfigState()
    {
        ApplyFingerConfigState("left", _vm.LeftFingers);
        ApplyFingerConfigState("right", _vm.RightFingers);
    }

    private void ApplyFingerConfigState(string side, ObservableCollection<FingerRuntimeVm> fingers)
    {
        var hand = string.Equals(side, "left", StringComparison.OrdinalIgnoreCase) ? _config.Hands.Left : _config.Hands.Right;
        _suppressFingerConfigSave = true;
        try
        {
            foreach (var finger in fingers)
            {
                if (hand.Fingers.TryGetValue(finger.Name, out var fingerConfig))
                {
                    finger.Active = fingerConfig.Enabled;
                    finger.CalibratedOpenRaw = fingerConfig.CalibratedOpenRaw;
                    finger.CalibratedClosedRaw = fingerConfig.CalibratedClosedRaw;
                }
                else
                {
                    finger.Active = true;
                    finger.CalibratedOpenRaw = -1;
                    finger.CalibratedClosedRaw = -1;
                }
            }
        }
        finally
        {
            _suppressFingerConfigSave = false;
        }
    }

    private bool TryPrepareFirmwareConfig(out FirmwareConfig firmwareConfig, out string error)
    {
        var target = FirmwareTargetCatalog.NormalizeTarget(_vm.FirmwareTarget);
        var definition = FirmwareTargetCatalog.Get(target);
        firmwareConfig = new FirmwareConfig
        {
            Target = target,
            ReportRateHz = Math.Clamp(_vm.FirmwareReportRateHz, 10, 240),
            VersionTag = _vm.SelectedFirmwarePackage?.Version ?? _config.Firmware.VersionTag,
            ThumbPin = _vm.FirmwareThumbPin,
            IndexPin = _vm.FirmwareIndexPin,
            MiddlePin = _vm.FirmwareMiddlePin,
            RingPin = _vm.FirmwareRingPin,
            PinkyPin = _vm.FirmwarePinkyPin,
            TrackingSwitchPin = _vm.FirmwareTrackingSwitchPin,
            TrackingSwitchMode = _vm.FirmwareTrackingSwitchMode,
            JoystickVrxPin = _vm.FirmwareJoystickVrxPin,
            JoystickVryPin = _vm.FirmwareJoystickVryPin,
            JoystickSwPin = _vm.FirmwareJoystickSwPin,
            BatteryAdcPin = _vm.FirmwareBatteryAdcPin,
            BatteryChargePin = _vm.FirmwareBatteryChargePin,
            ButtonSystemPin = _vm.FirmwareButtonSystemPin,
            ButtonAPin = _vm.FirmwareButtonAPin,
            ButtonBPin = _vm.FirmwareButtonBPin,
        HapticPin = _vm.FirmwareHapticPin,
        HapticDuty = _vm.FirmwareHapticDuty,
        HapticPulseMs = _vm.FirmwareHapticPulseMs
        };

        var adcPins = new[]
        {
            firmwareConfig.ThumbPin,
            firmwareConfig.IndexPin,
            firmwareConfig.MiddlePin,
            firmwareConfig.RingPin,
            firmwareConfig.PinkyPin
        };

        if (string.IsNullOrWhiteSpace(_vm.FirmwarePort))
        {
            error = "请先选择刷写串口。";
            return false;
        }

        if (adcPins.Any(pin => !FirmwareTargetCatalog.IsValidAdcPin(target, pin)))
        {
            error = $"GPIO 选择超出 {definition.Label} 的 ADC 范围，请重新检查五根手指。";
            return false;
        }

        if (!FirmwareTargetCatalog.IsValidTrackingSwitchPin(target, firmwareConfig.TrackingSwitchPin))
        {
            error = "追踪开关引脚选择无效。";
            return false;
        }

        if (!FirmwareTargetCatalog.IsValidOptionalAdcPin(target, firmwareConfig.JoystickVrxPin)
            || !FirmwareTargetCatalog.IsValidOptionalAdcPin(target, firmwareConfig.JoystickVryPin))
        {
            error = $"摇杆 VRX / VRY 选择超出 {definition.Label} 的 ADC 范围。";
            return false;
        }

        if (!FirmwareTargetCatalog.IsValidOptionalSwitchPin(target, firmwareConfig.JoystickSwPin))
        {
            error = "摇杆按键 GPIO 选择无效。";
            return false;
        }

        if (!FirmwareTargetCatalog.IsValidOptionalAdcPin(target, firmwareConfig.BatteryAdcPin))
        {
            error = $"电池检测 ADC 超出 {definition.Label} 的 ADC 范围。";
            return false;
        }

        if (!FirmwareTargetCatalog.IsValidOptionalSwitchPin(target, firmwareConfig.BatteryChargePin))
        {
            error = "充电检测 GPIO 选择无效。";
            return false;
        }

        if (!Esp32C3PinCatalog.IsValidTrackingSwitchMode(firmwareConfig.TrackingSwitchMode))
        {
            error = "追踪开关模式无效。";
            return false;
        }

        if (firmwareConfig.TrackingSwitchPin < 0)
        {
            firmwareConfig.TrackingSwitchMode = "disabled";
        }
        else if (adcPins.Contains(firmwareConfig.TrackingSwitchPin))
        {
            error = "追踪开关引脚不能和手指 ADC 引脚重复。";
            return false;
        }

        if (firmwareConfig.JoystickVrxPin >= 0
            && (adcPins.Contains(firmwareConfig.JoystickVrxPin)
                || firmwareConfig.JoystickVrxPin == firmwareConfig.TrackingSwitchPin))
        {
            error = firmwareConfig.JoystickVrxPin == firmwareConfig.TrackingSwitchPin
                ? "摇杆 VRX 不能和追踪开关 GPIO 重复。"
                : "摇杆 VRX 不能和手指 ADC 引脚重复。";
            return false;
        }

        if (firmwareConfig.JoystickVryPin >= 0
            && (adcPins.Contains(firmwareConfig.JoystickVryPin)
                || firmwareConfig.JoystickVryPin == firmwareConfig.TrackingSwitchPin
                || firmwareConfig.JoystickVryPin == firmwareConfig.JoystickVrxPin))
        {
            error = firmwareConfig.JoystickVryPin == firmwareConfig.JoystickVrxPin
                ? "摇杆 VRX 和 VRY 不能使用同一个 ADC GPIO。"
                : firmwareConfig.JoystickVryPin == firmwareConfig.TrackingSwitchPin
                    ? "摇杆 VRY 不能和追踪开关 GPIO 重复。"
                    : "摇杆 VRY 不能和手指 ADC 引脚重复。";
            return false;
        }

        if (firmwareConfig.JoystickSwPin >= 0
            && (adcPins.Contains(firmwareConfig.JoystickSwPin)
                || firmwareConfig.JoystickSwPin == firmwareConfig.TrackingSwitchPin
                || firmwareConfig.JoystickSwPin == firmwareConfig.JoystickVrxPin
                || firmwareConfig.JoystickSwPin == firmwareConfig.JoystickVryPin))
        {
            error = "摇杆按键 GPIO 不能和已有 ADC / 开关 GPIO 重复。";
            return false;
        }

        if (firmwareConfig.BatteryAdcPin >= 0
            && (adcPins.Contains(firmwareConfig.BatteryAdcPin)
                || firmwareConfig.BatteryAdcPin == firmwareConfig.JoystickVrxPin
                || firmwareConfig.BatteryAdcPin == firmwareConfig.JoystickVryPin))
        {
            error = "电池检测 ADC 不能和手指或摇杆轴 GPIO 重复。";
            return false;
        }

        if (firmwareConfig.BatteryChargePin >= 0
            && (adcPins.Contains(firmwareConfig.BatteryChargePin)
                || firmwareConfig.BatteryChargePin == firmwareConfig.TrackingSwitchPin
                || firmwareConfig.BatteryChargePin == firmwareConfig.JoystickVrxPin
                || firmwareConfig.BatteryChargePin == firmwareConfig.JoystickVryPin
                || firmwareConfig.BatteryChargePin == firmwareConfig.JoystickSwPin
                || firmwareConfig.BatteryChargePin == firmwareConfig.BatteryAdcPin))
        {
            error = "充电检测 GPIO 不能和已有 ADC / 开关 GPIO 重复。";
            return false;
        }

        _config.Firmware = firmwareConfig;
        _config.Firmware.LastPackageId = _vm.SelectedFirmwarePackage?.Id ?? _config.Firmware.LastPackageId;
        _configStore.Save(_config);
        _vm.FirmwareVersionTag = firmwareConfig.VersionTag;
        error = string.Empty;
        return true;
    }

    private async Task FlashSelectedFirmwarePackageAsync(FirmwarePackageVm package)
    {
        try
        {
            if (!TryPrepareFirmwareConfig(out var firmwareConfig, out var error))
            {
                SetPinnedStatusLine(error, 4);
                return;
            }

            // 刷写前必须放开串口（USB 读取器占用时刷写工具打不开端口）
            _usbRuntimeReader.Stop();

            ResetFirmwareLogs();
            SetFirmwareBusy(true, "正在准备固件刷写...");
            AppendFriendlyFirmwareLine($"已选择固件包：{package.Summary}");
            AppendFriendlyFirmwareLine($"目标串口：{_vm.FirmwarePort}");

            // 按工具输出的 [stage] 行推进真实进度：bootloader → partitions → firmware
            void OnFlashLine(string line)
            {
                var trimmed = line.Trim();
                double fraction;
                string label;

                if (trimmed.Contains("[stage] bootloader", StringComparison.OrdinalIgnoreCase))
                {
                    fraction = 0.10;
                    label = "正在写入 bootloader";
                }
                else if (trimmed.Contains("[stage] partitions", StringComparison.OrdinalIgnoreCase))
                {
                    fraction = 0.35;
                    label = "正在写入分区表";
                }
                else if (trimmed.Contains("[stage] firmware", StringComparison.OrdinalIgnoreCase))
                {
                    fraction = 0.60;
                    label = "正在写入固件";
                }
                else
                {
                    return;
                }

                FirmwarePageView?.SetFlashProgress(fraction, label);
                SetPinnedStatusLine(label + "…", 2);
            }

            var flashPayload = await FirmwareToolClient.RunJsonAsync(
                new[]
                {
                    "flash-package",
                    "--port",
                    _vm.FirmwarePort,
                    "--manifest",
                    package.ManifestPath
                },
                OnFlashLine);

            AppendFirmwareToolPayload(flashPayload);
            if (!flashPayload["ok"]?.GetValue<bool>() ?? false)
            {
                throw new InvalidOperationException(flashPayload["message"]?.GetValue<string>() ?? "固件包刷写失败。");
            }

            var usedPort = flashPayload["port"]?.GetValue<string>() ?? _vm.FirmwarePort;
            if (!string.IsNullOrWhiteSpace(usedPort))
            {
                _vm.FirmwarePort = usedPort;
            }

            FirmwarePageView?.SetFlashProgress(1.0, "固件写入完成");
            AppendFriendlyFirmwareLine("固件写入完成，等待设备重启...");
            // 这一步只是"等串口回来"，失败不代表固件没刷进去；绝不能因为它失败就跳过运行配置写入。
            try
            {
                await WaitForDeviceAfterFlashAsync();
            }
            catch (Exception ex)
            {
                AppendFriendlyFirmwareLine($"未在预期时间内读到设备状态（继续写入运行配置）: {ex.Message}");
            }

            if (IsImuFirmwarePackage(package))
            {
                // IMU 固件只关心 IMU 引脚/频率，和电位器引脚无关
                if (ShouldSkipPostFlashImuConfig(package))
                {
                    AppendFriendlyFirmwareLine("当前选择与内置 IMU 默认配置一致，已跳过。进行配置写入");
                }
                else
                {
                    SetFirmwareBusy(true, "正在写入 IMU 配置...");
                    try
                    {
                        await ApplyImuConfigAfterFlashAsync();
                    }
                    catch (Exception ex)
                    {
                        AppendFriendlyFirmwareLine($"写入 IMU 配置失败（固件本身已刷入）: {ex.Message}");
                    }
                }
            }
            else if (ShouldSkipPostFlashRuntimeConfig(package, firmwareConfig)
                     && DeviceMatchesSelectedReportRate(firmwareConfig.ReportRateHz))
            {
                AppendFriendlyFirmwareLine("当前选择与内置固件默认值一致，已跳过。进行配置写入");
            }
            else
            {
                SetFirmwareBusy(true, "正在写入设备运行配置...");
                try
                {
                    await ApplyRuntimeFirmwareConfigAsync(firmwareConfig);
                }
                catch (Exception ex)
                {
                    AppendFriendlyFirmwareLine($"写入运行配置失败（固件本身已刷入）: {ex.Message}");
                }
            }

            SetFirmwareBusy(true, "正在验证固件版本...");
            var verifyPayload = await WaitForFirmwareVerificationAsync();
            AppendFirmwareToolPayload(verifyPayload);
            if (!verifyPayload["ok"]?.GetValue<bool>() ?? false)
            {
                var fallbackMessage = verifyPayload["message"]?.GetValue<string>() ?? "固件验证失败。";
                throw new InvalidOperationException(await ResolveFirmwareVerificationFailureMessageAsync(_vm.FirmwarePort, fallbackMessage));
            }

            UpdateFirmwareDetectionFromToolPayload(verifyPayload);
            // 只探刚刷写的这个串口，避免把所有无关 COM 口都等一遍超时（原来 ~5 秒）
            await RefreshDevicesAsync(ignoreFirmwareBusy: true, forceSerialProbe: false, forceProbePort: _vm.FirmwarePort);
            // RefreshDevicesAsync 末尾会调 ApplySelectedDeviceState()，用设备对象里的
            // 旧 FirmwareVersion 覆盖检测值（设备刚重启时那份数据还是刷写前的）。
            // 这里再用一次验证结果覆盖回来，保证界面显示的是刚刷进去的固件。
            UpdateFirmwareDetectionFromToolPayload(verifyPayload);
            SetPinnedStatusLine($"刷写完成：{BuildDetectedFirmwareSummary()}", 6);
            AppendFriendlyFirmwareLine($"刷写完成：{BuildDetectedFirmwareSummary()}");
            MaybeShowTrayNotification("OpenFinger 刷写完成", BuildDetectedFirmwareSummary(), ClientNotificationKind.Flash, Forms.ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            var message = FormatFirmwareFailure("固件刷写", ex);
            SetPinnedStatusLine(message, 8);
            AppendFriendlyFirmwareLine(message);

            // 只显示"固件包刷写失败"没法定位问题：把工具的实际输出（espflash 报错）也贴出来。
            var diagnostic = ExtractFlashFailureDetail(_vm.FirmwareOutput);
            if (!string.IsNullOrWhiteSpace(diagnostic))
            {
                AppendFriendlyFirmwareLine($"刷写工具输出：{diagnostic}");
            }

            MaybeShowTrayNotification("OpenFinger 刷写失败", message, ClientNotificationKind.Flash, Forms.ToolTipIcon.Error);
        }
        finally
        {
            SetFirmwareBusy(false);
            RefreshUiFromState();
        }
    }

    // 每只手最近一次上报的物理按键位（bit0=系统, bit1=A/X, bit2=B/Y）。按手存，不依赖设备 IP。
    private readonly ConcurrentDictionary<string, int> _physicalButtonFlags = new();

    private int GetPhysicalButtonFlags(string side)
    {
        return _physicalButtonFlags.TryGetValue(side, out var flags) ? flags : 0;
    }

    private void OnPacketReceived(string sourceIp, int[] raws, int mask, bool? trackingEnabled, int? joystickRawX, int? joystickRawY, bool? joystickPressed, int buttonFlags)
    {
        var nowUtc = DateTime.UtcNow;

        if (!sourceIp.StartsWith("usb:", StringComparison.OrdinalIgnoreCase))
        {
            _lastUdpFrameUtc = nowUtc;   // 正在通过 Wi-Fi 收数据
        }
        var side = ResolveSideForSourceIp(sourceIp);
        _physicalButtonFlags[side] = buttonFlags;
        UpdateRuntimeCache(side, raws, mask, trackingEnabled, joystickRawX, joystickRawY, joystickPressed, nowUtc);
        PublishRuntimeFrame();
        lock (_latestRuntimePacketLock)
        {
            _latestRuntimeSourceIp = sourceIp;
            _latestRuntimeSide = side;
            _latestRuntimeMask = mask;
            _latestRuntimeTrackingEnabled = trackingEnabled;
            _latestRuntimeJoystickRawX = joystickRawX;
            _latestRuntimeJoystickRawY = joystickRawY;
            _latestRuntimeJoystickPressed = joystickPressed;
            _latestRuntimePacketUtc = nowUtc;
        }

        var trackingText = trackingEnabled.HasValue ? $" tracking={(trackingEnabled.Value ? 1 : 0)}" : string.Empty;
        var joystickText = joystickRawX.HasValue || joystickRawY.HasValue || joystickPressed.HasValue
            ? $" joy=({(joystickRawX?.ToString() ?? "-")},{(joystickRawY?.ToString() ?? "-")},{(joystickPressed.HasValue ? (joystickPressed.Value ? "1" : "0") : "-")})"
            : string.Empty;
        var line = $"[{nowUtc.ToLocalTime():HH:mm:ss}] {sourceIp} mask={mask}{trackingText}{joystickText} raw={string.Join(",", raws)}";
        _runtimeLines.Enqueue(line);
        while (_runtimeLines.Count > MaxRuntimeLogLines)
        {
            _runtimeLines.TryDequeue(out _);
        }

        Interlocked.Exchange(ref _runtimeUiDirty, 1);
    }

    private void OnImuReceived(string sourceIp, uint seq, uint millis, int ax, int ay, int az, int gx, int gy, int gz)
    {
        lock (_imuLock)
        {
            _imuAx = ax;
            _imuAy = ay;
            _imuAz = az;
            _imuGx = gx;
            _imuGy = gy;
            _imuGz = gz;
            _imuUpdatedUtc = DateTime.UtcNow;
        }
    }

    /// <summary>
    /// 从真实手柄取手背姿态。
    ///
    /// 手柄绑在小臂末端（手腕外侧横放），它的坐标系和掌骨不同：
    ///   hand = controllerRotation ⊗ mount
    /// mount 由校准求出（见 CalibrateControllerMount）。
    /// 返回 false 表示手柄不可用，调用侧回退到手背 IMU。
    /// </summary>
    private bool TryGetHandFromController(out System.Windows.Media.Media3D.Quaternion hand)
    {
        hand = default;

        if (_vrControllerReader is null || !_vrControllerReader.IsAvailable)
        {
            return false;
        }

        try
        {
            var (left, right) = _vrControllerReader.ReadPoses();
            var pose = IsLeftSide(ResolveImuHandSide()) ? left : right;
            if (!pose.Valid)
            {
                return false;
            }

            var controller = MakeQuat(pose.Qw, pose.Qx, pose.Qy, pose.Qz);
            if (controller.W * controller.W + controller.X * controller.X
                + controller.Y * controller.Y + controller.Z * controller.Z < 1e-9)
            {
                return false;
            }

            controller.Normalize();

            // 应用安装偏移（手柄系 → 手背系）
            var calibration = _imuCalibration;
            if (calibration is { HasControllerMount: true })
            {
                var mount = MakeQuat(
                    calibration.ControllerMountW,
                    calibration.ControllerMountX,
                    calibration.ControllerMountY,
                    calibration.ControllerMountZ);
                mount.Normalize();
                hand = MultiplyQuat(controller, mount);
            }
            else
            {
                hand = controller;
            }

            hand.Normalize();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static double NormalizeDeg(double angle)
    {
        angle %= 360.0;
        if (angle > 180.0)
        {
            angle -= 360.0;
        }
        else if (angle <= -180.0)
        {
            angle += 360.0;
        }

        return angle;
    }

    /// <summary>
    /// 由两颗加速度计的重力方向相对倾斜角（绕 axisHand 的带符号角，度）。
    /// 输入为手背/手指（已用安装旋转 R_m 转到手背系）的加速度向量（g）。
    /// 推导：伸直时 R_m·a_f ≈ a_h；手指绕轴 n 弯 θ 后 R_m·a_f = Bᵀ·a_h，
    /// 把两者投影到垂直于 n 的平面上，夹角就是 θ（与手掌整体朝向无关）。
    /// 这里按公式 θ = -atan2(n·(p×q), p·q) 取正为握拳方向。
    /// 重力几乎平行于轴时投影过小（p/q 长度不足）返回 false。
    /// </summary>
    private static bool TryComputeTiltRawDeg(
        System.Windows.Media.Media3D.Vector3D aHand,
        System.Windows.Media.Media3D.Vector3D aFingerInHand,
        System.Windows.Media.Media3D.Vector3D axisHand,
        out double tiltDeg)
    {
        tiltDeg = 0.0;
        var axisLength = axisHand.Length;
        if (axisLength < 1e-6)
        {
            return false;
        }

        var n = axisHand;
        n.Normalize();
        var p = aHand - (n * System.Windows.Media.Media3D.Vector3D.DotProduct(aHand, n));
        var q = aFingerInHand - (n * System.Windows.Media.Media3D.Vector3D.DotProduct(aFingerInHand, n));
        if (p.Length < 0.25 || q.Length < 0.25)
        {
            return false;
        }

        p.Normalize();
        q.Normalize();
        var sin = System.Windows.Media.Media3D.Vector3D.DotProduct(
            n, System.Windows.Media.Media3D.Vector3D.CrossProduct(p, q));
        var cos = Math.Clamp(
            System.Windows.Media.Media3D.Vector3D.DotProduct(p, q), -1.0, 1.0);
        tiltDeg = -Math.Atan2(sin, cos) * 180.0 / Math.PI;
        return double.IsFinite(tiltDeg);
    }

    /// <summary>
    /// 从校准存档重建 v10 运行时配置（每指固定安装旋转 + 弯曲/张开轴 + 倾斜零点）。
    /// 整体替换数组引用，UDP 线程无锁读取快照即可。
    /// </summary>
    private void RefreshImuAxisRuntimeConfig()
    {
        var configs = new ImuAxisRuntimeConfig?[5];
        var calibration = _imuCalibration;
        if (calibration is not null && calibration.Fingers is not null)
        {
            for (var i = 0; i < 5 && i < calibration.Fingers.Count; i++)
            {
                var entry = calibration.Fingers[i];
                if (!entry.Valid || !entry.HasGyroAxis || !entry.HasMount)
                {
                    continue;
                }

                var mount = MakeQuat(entry.MountW, entry.MountX, entry.MountY, entry.MountZ);
                mount.Normalize();
                var bendHand = new System.Windows.Media.Media3D.Vector3D(
                    entry.GyroAxisX, entry.GyroAxisY, entry.GyroAxisZ);
                if (bendHand.Length < 1e-6)
                {
                    continue;
                }

                bendHand.Normalize();
                var bendFinger = RotateVector(ConjugateQuat(mount), bendHand);
                if (bendFinger.Length < 1e-6)
                {
                    continue;
                }

                bendFinger.Normalize();
                var config = new ImuAxisRuntimeConfig
                {
                    Mount = mount,
                    BendAxisHand = bendHand,
                    BendAxisFinger = bendFinger,
                    TiltZeroDeg = entry.TiltZeroDeg,
                    SplayTiltZeroDeg = entry.SplayTiltZeroDeg,
                };

                if (entry.HasGyroSplayAxis && entry.SplayDeg > 8.0)
                {
                    var splayHand = new System.Windows.Media.Media3D.Vector3D(
                        entry.GyroSplayAxisX, entry.GyroSplayAxisY, entry.GyroSplayAxisZ);
                    if (splayHand.Length > 1e-6)
                    {
                        splayHand.Normalize();
                        // 张开轴必须垂直于弯曲轴
                        splayHand -= bendHand * System.Windows.Media.Media3D.Vector3D.DotProduct(splayHand, bendHand);
                        if (splayHand.Length > 1e-4)
                        {
                            splayHand.Normalize();
                            var splayFinger = RotateVector(ConjugateQuat(mount), splayHand);
                            if (splayFinger.Length > 1e-4)
                            {
                                splayFinger.Normalize();
                                config.HasSplay = true;
                                config.SplayAxisHand = splayHand;
                                config.SplayAxisFinger = splayFinger;
                            }
                        }
                    }
                }

                configs[i] = config;
            }
        }

        System.Threading.Volatile.Write(ref _imuAxisRuntimeConfig, configs);
    }

    private bool HasGyroVectorCalibration()
    {
        var calibration = _imuCalibration;
        if (calibration is null)
        {
            return false;
        }

        for (var i = 0; i < 5 && i < calibration.Fingers.Count; i++)
        {
            var entry = calibration.Fingers[i];
            if (entry.Valid && entry.HasGyroAxis && entry.HasMount)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// v10 输出：不经过任何姿态四元数，直接读取 UDP 线程维护的
    /// 陀螺投影积分弯曲角 + 加速度倾斜校正结果。
    /// </summary>
    private void UpdateImuGyroVectorOutputs()
    {
        var nowUtc = DateTime.UtcNow;
        var seen = new bool[6];
        var gyroValid = new bool[6];
        var ageSec = new double[6];
        lock (_quatLock)
        {
            for (var ch = 0; ch < 6; ch++)
            {
                seen[ch] = _quatSeen[ch];
                gyroValid[ch] = _quatGyroValid[ch];
                ageSec[ch] = _quatUpdatedUtc[ch] == DateTime.MinValue
                    ? double.MaxValue
                    : (nowUtc - _quatUpdatedUtc[ch]).TotalSeconds;
            }
        }

        var handFresh = seen[0] && gyroValid[0] && ageSec[0] <= 2.0;
        var unidirectional = ImuPageView?.UnidirectionalBend ?? true;
        for (var finger = 1; finger <= 5; finger++)
        {
            var index = finger - 1;
            var entry = GetFingerCalibration(index);
            var fresh = handFresh && seen[finger] && gyroValid[finger] && ageSec[finger] <= 2.0;
            if (!fresh || entry is null || !entry.HasGyroAxis)
            {
                _imuSplay[index] = 0.0;
                _imuCurl[index] = 0.0;
                _imuCurlRawDeg[index] = 0.0;
                ResetImuAngleUnwrap(index);
                ResetImuYawFrameState(index);
                ResetImuGyroRelState(index);
                _signalConditioner.ResetFinger(index, 0.0, 0.0);
                continue;
            }

            double bendDeg;
            double splayDeg;
            double tiltDeg;
            double splayTiltDeg;
            bool angleValid;
            lock (_imuGyroLock)
            {
                angleValid = _imuGyroAngleValid[index];
                bendDeg = _imuBendDeg[index];
                splayDeg = _imuSplayDeg[index];
                tiltDeg = _imuTiltDeg[index];
                splayTiltDeg = _imuSplayTiltDeg[index];
            }

            if (!angleValid)
            {
                _imuCurl[index] = 0.0;
                _imuCurlRawDeg[index] = 0.0;
                _imuSplay[index] = 0.0;
                continue;
            }

            var magnitude = Math.Max(0.0, bendDeg);
            AdaptiveCurlRange(index, magnitude, nowUtc);
            _imuCurl[index] = Math.Clamp(magnitude / Math.Max(_imuCurlRangeDeg[index], 10.0), 0.0, 1.0);
            _imuCurlRawDeg[index] = bendDeg;

            if (unidirectional)
            {
                _imuSplay[index] = 0.0;
            }
            else if (entry.HasGyroSplayAxis && entry.SplayDeg > 8.0)
            {
                _imuSplay[index] = Math.Clamp(splayDeg / entry.SplayDeg, -1.0, 1.0);
            }
            else
            {
                _imuSplay[index] = 0.0;
            }

            LogImuDiag(index, $"gyro f{finger} bend={bendDeg:F1} tilt={tiltDeg:F1} splay={splayDeg:F1} "
                              + $"splayTilt={splayTiltDeg:F1} curl={_imuCurl[index]:F3} range={_imuCurlRangeDeg[index]:F1}");
            LogImuBurst(index, $"f{finger} bend={bendDeg:F1} tilt={tiltDeg:F1} curl={_imuCurl[index]:F3}");
        }

        ApplyImuDeadzone();
        SmoothImuOutputs();
    }

    /// <summary>
    /// 从 6 路四元数算出五指张开量（-1..1）。
    /// 算法照 ImmersiveGloves：先除掉 curl，再取相对手背的 yaw；没有磁力计所以靠慢速基线抑制漂移。
    /// </summary>
    private void UpdateImuSplay()
    {
        EnsureImuCalibrationLoaded();

        // v10 校准：完全不使用四元数，走陀螺轴投影积分 + 加速度重力倾斜校正。
        if (HasGyroVectorCalibration())
        {
            UpdateImuGyroVectorOutputs();
            return;
        }

        var handSeen = _quatSeen[0] && (DateTime.UtcNow - _quatUpdatedUtc[0]).TotalSeconds <= 2.0;
        var handImuFresh = handSeen;
        var handImuRaw = MakeQuat(_quatW[0], _quatX[0], _quatY[0], _quatZ[0]);
        handImuRaw = NormalizeQuatOrDefault(handImuRaw, System.Windows.Media.Media3D.Quaternion.Identity);

        EnsureImuCalibrationLoaded();

        // ── 手背姿态来源：优先真实手柄（光学 6DoF，无 yaw 漂移），回退手背 IMU ──
        //
        // 手柄绑在小臂末端（手腕外侧横放），与掌骨之间差一个固定安装角。
        // 校准时求出 mount（手柄系 → 手背系），运行时 hand = controllerRotation ⊗ mount。
        var hand = default(System.Windows.Media.Media3D.Quaternion);
        var handFromController = TryGetHandFromController(out hand);

        if (!handFromController)
        {
            if (!handSeen)
            {
                return;
            }

            hand = MakeQuat(_quatW[0], _quatX[0], _quatY[0], _quatZ[0]);
        }

        if (hand.W * hand.W + hand.X * hand.X + hand.Y * hand.Y + hand.Z * hand.Z < 1e-9)
        {
            return;
        }

        hand.Normalize();
        _imuHandFromController = handFromController;

        // 帧间增量相对姿态必须用「未经 yaw 拉回」的原始手背姿态：
        // 若在相邻两帧之间对其中一颗 IMU 单独施加 yaw 修正，这个修正会被
        // Δhand 当成真实转动写进相对姿态，反而制造出假弯曲/假张开。
        // 增量本身已消除每颗 IMU 固定的 yaw 偏置，不再需要对手背单独做 yaw 拉回。
        var handRaw = hand;

        // ── 手背 yaw 漂移抑制（参考 SlimeVR 的 RestDetector + StayAligned） ──
        //
        // 6 轴 IMU 的 yaw 不可观测，会持续漂移。这里对「手背」这一个传感器做静止锁定：
        //   静止（变化 < 2°/1s）时锁定当前姿态，之后每帧把 yaw 朝锁定值拉回 0.40°/s
        //   （BMI160 在 SlimeVR 里就是 0.40°/s 这一档）。
        //
        // 手套专用约束：只在手指接近伸直时校正。手指弯曲说明手在活动，
        // 此时校正会吃掉真实动作，反而让弯曲量变小。
        // 用上一帧的 curl 判断，因为本帧的 curl 还没算出来。
        //
        // 手柄（光学追踪）不需要校正 —— 它没有 yaw 漂移。
        if (!handFromController && _imuCalibration is not null)
        {
            var fingersStraight = IsHandNearlyStraight();
            hand = _yawDriftSuppressor.Suppress(hand, fingersStraight);
        }
        else
        {
            _yawDriftSuppressor.Reset();
        }

        var nowUtc = DateTime.UtcNow;
        for (var finger = 1; finger <= 5; finger++)
        {
            var index = finger - 1;
            if (!_quatSeen[finger] || (DateTime.UtcNow - _quatUpdatedUtc[finger]).TotalSeconds > 2.0)
            {
                _imuSplay[index] = 0.0;
                // 通道断开后旧弯曲值必须清掉，否则手背还在、这根手指的 IMU 掉了，
                // _imuCurl 里残留的最后一个值会被一直发布成"手指冻结在弯着"。
                _imuCurl[index] = 0.0;
                _imuCurlRawDeg[index] = 0.0;
                ResetImuAngleUnwrap(index);
                ResetImuYawFrameState(index);
                ResetImuGyroRelState(index);
                _signalConditioner.ResetFinger(index, 0.0, 0.0);
                continue;
            }

            var q = MakeQuat(_quatW[finger], _quatX[finger], _quatY[finger], _quatZ[finger]);
            if (q.W * q.W + q.X * q.X + q.Y * q.Y + q.Z * q.Z < 1e-9)
            {
                continue;
            }

            q.Normalize();

            // 手指相对手背的姿态，必须在「手背坐标系」里表达。
            // 机制 1（每指独立关节对齐，默认关闭）：若启用且该校准带了 joint_alignment，
            // 先把该指 IMU 转到关节对齐坐标系 finger_aligned = conj(joint_alignment) ⊗ finger。
            var entry = GetFingerCalibration(index);
            var fingerAligned = q;
            if (_useJointAlignment && entry is not null && entry.HasJointAlignment)
            {
                var jointAlignment = MakeQuat(entry.JointAlignW, entry.JointAlignX, entry.JointAlignY, entry.JointAlignZ);
                jointAlignment.Normalize();
                fingerAligned = MultiplyQuat(ConjugateQuat(jointAlignment), q);
            }

            // 6 轴 IMU 没有磁力计：每颗 IMU 上电后各自以不同的世界 yaw 锚定，
            // 直接用 rel = conj(hand) ⊗ finger 时，翻掌会把这个固定 yaw 偏置旋转成
            // 假的俯仰/滚转 —— 表现就是「伸直状态下翻掌，手指却握拳」。
            // 这里在线解出每指的 yaw 偏置 ψ 并补偿：
            //   rel = conj(hand) ⊗ Rz(ψ) ⊗ finger
            // 注意：帧间增量递推 rel(t)=conj(Δh)⊗rel(t-1)⊗Δf 与直接绝对法在数学上
            // 完全等价（把 H0⁻¹F0 代进去会还原成 H_t⁻¹F_t），不会消掉 ψ，所以不能用它。
            // 方案 2（v9 校准）：relative 由角速度差分积分维护，世界 yaw 完全不参与；
            //    rel(t) = conj(Δh) ⊗ rel(t-1) ⊗ Δf，静止时再向绝对相对姿态慢速融合。
            // 旧校准（无 Mount）：继续走 v8 的绝对姿态 + 在线 ψ 补偿路径。
            var rel = UpdateImuRelativeQuat(index, handRaw, fingerAligned, handFromController, nowUtc,
                handImuRaw, q, handImuFresh);
            UpdateImuStillness(index, q, rel, nowUtc);

            var curl = PitchDegrees(rel);
            if (curl > 60 && curl < 181)
            {
                curl = -180;
            }
            else if (curl > 0 && curl <= 60)
            {
                curl = 0;
            }

            curl = Math.Clamp(curl < 0 ? 95 + curl : curl, 0, 95);

            // 单向弯曲模式：横向摆动整体丢弃，splay 恒为 0，弯曲只取绕弯曲轴的 twist 分量。
            // 这样无论怎么左右晃手指，驱动侧都不会出现横向摆动。
            var unidirectional = ImuPageView?.UnidirectionalBend ?? true;
            if (unidirectional)
            {
                _imuSplay[index] = 0.0;

                if (_imuCurlBaselineSamples[index] < 25)
                {
                    _imuCurlBaselineSamples[index]++;
                    _imuCurlBaseline[index] += (curl - _imuCurlBaseline[index]) / _imuCurlBaselineSamples[index];
                }

                if (TryGetUnidirectionalCurl(index, rel, out var signedAngle))
                {
                    // 先做帧间展开，再取幅度：指中安装的累计角度会超过 180°，
                    // 不展开就会折叠成"越弯越直"。
                    var unwrapped = UnwrapImuAngle(index, signedAngle, nowUtc);
                    var magnitude = Math.Abs(unwrapped);

                    // 静止自动重锚（参考 SlimeVR 的漂移管理思路）：
                    // 6 轴 IMU 的 yaw 不可观测，每颗自由漂移，漂移会直接污染 rel。
                    // 手指静止且明显接近伸直时，把 Ref 缓慢拉向当前姿态，把漂移吃掉。
                    // 只在小角度时动手，握拳/半弯状态完全不动，不会吃掉真实弯曲。
                    var anchored = AutoReanchorReference(index, rel, nowUtc, handRaw);

                    AdaptiveCurlRange(index, magnitude, nowUtc);
                    _imuCurl[index] = Math.Clamp(magnitude / Math.Max(_imuCurlRangeDeg[index], 10.0), 0.0, 1.0);
                    // 显示带符号的 raw：伸直时应接近 0，往掌心弯为固定符号。
                    _imuCurlRawDeg[index] = unwrapped;

                    // 姿态诊断：手掌姿态变化时，看这几个量就能定位问题来源
                    //   relTotal = conj(Ref)⊗rel 的总旋转角（rel 真的变了多少）
                    //   handTilt = 手背相对「世界竖直」的倾角（判断手掌朝向）
                    //   如果 relTotal 小但 raw 大 → 是投影轴的问题
                    //   如果 relTotal 本身就大     → 是 rel 被污染了（融合问题）
                    var relToRef = MultiplyQuat(ConjugateQuat(MakeQuat(entry.RefW, entry.RefX, entry.RefY, entry.RefZ)), rel);
                    var relTotal = 2.0 * Math.Acos(Math.Clamp(Math.Abs(relToRef.W), 0.0, 1.0)) * 180.0 / Math.PI;

                    LogImuDiag(index, $"uni f{finger} curl={_imuCurl[index]:F3} raw={signedAngle:F1} unw={unwrapped:F1} "
                                      + $"range={_imuCurlRangeDeg[index]:F1} relTotal={relTotal:F1}"
                                      + (anchored ? " reanchor" : string.Empty)
                                      + ImuAxisDiag(entry, rel));
                    LogImuBurst(index, $"f{finger} raw={signedAngle:F1} relRef={SignedAngleDegrees(MultiplyQuat(ConjugateQuat(MakeQuat(entry.RefW, entry.RefX, entry.RefY, entry.RefZ)), rel), new System.Windows.Media.Media3D.Vector3D(1,0,0)):F1} curl={_imuCurl[index]:F3}");
                }
                else
                {
                    var curlCorrected = Math.Clamp(Math.Abs(curl - _imuCurlBaseline[index]), 0.0, 95.0);
                    _imuCurl[index] = curlCorrected / 95.0;
                    _imuCurlRawDeg[index] = curl - _imuCurlBaseline[index];
                }

                continue;
            }

            if (entry is { HasSplayAxis: true } && entry.SplayDeg > 8.0)
            {
                // 有校准轴：直接把手背→手指的相对旋转投影到"张开轴"上
                var referenceQ = MakeQuat(entry.RefW, entry.RefX, entry.RefY, entry.RefZ);
                var relativeToReference = MultiplyQuat(ConjugateQuat(referenceQ), rel);
                var splayDeg = SignedAngleDegrees(
                    relativeToReference,
                    new System.Windows.Media.Media3D.Vector3D(entry.SplayAxisX, entry.SplayAxisY, entry.SplayAxisZ));
                _imuSplay[index] = Math.Clamp(splayDeg / entry.SplayDeg, -1.0, 1.0);
            }
            else
            {
                // 没有张开轴：旧的"除掉 curl 再取 yaw"+ 自适应基线
                var half = curl * Math.PI / 360.0;
                var curlQ = MakeQuat(Math.Cos(half), Math.Sin(half), 0, 0);
                var decurled = MultiplyQuat(curlQ, q);
                var splayRaw = YawDegrees(MultiplyQuat(hand, ConjugateQuat(decurled)));

                if (!_imuSplayBaselineReady[index])
                {
                    _imuSplayBaseline[index] = splayRaw;
                    _imuSplayBaselineReady[index] = true;
                }
                else if (curl < 12)
                {
                    // 静止时回锚快（漂移主要发生在静止期），动起来就放慢避免把真实张开吃掉
                    var anchorRate = _imuStillSeconds[index] >= 1.0 ? 0.25 : 0.02;
                    _imuSplayBaseline[index] += (splayRaw - _imuSplayBaseline[index]) * anchorRate;
                }

                // 归一化到 ±60°，不容易打满；万一已经饱和，就用更快的速率把基线拉回
                var normalized = (splayRaw - _imuSplayBaseline[index]) / 60.0;
                if (Math.Abs(normalized) > 0.8)
                {
                    var pullRate = _imuStillSeconds[index] >= 1.0 ? 0.2 : 0.05;
                    _imuSplayBaseline[index] += (splayRaw - _imuSplayBaseline[index]) * pullRate;
                    normalized = (splayRaw - _imuSplayBaseline[index]) / 60.0;
                }

                _imuSplay[index] = Math.Clamp(normalized, -1.0, 1.0);
            }
            // 前 25 帧当作静止，取平均作为基线（抵消 IMU 安装角偏移）
            if (_imuCurlBaselineSamples[index] < 25)
            {
                _imuCurlBaselineSamples[index]++;
                _imuCurlBaseline[index] += (curl - _imuCurlBaseline[index]) / _imuCurlBaselineSamples[index];
            }

            // 做过两姿态校准（伸直/握拳）就用校准结果，否则退回自动基线换算
            if (TryGetCalibratedCurl(index, rel, out var calibratedCurl, out var angleDeg))
            {
                // 自适应量程：用实测峰值当分母，避免校准的 FistDeg 偏小导致一弯就满。
                // 峰值缓慢衰减（每分钟 -1.5%），这样手指活动范围变了也能跟上。
                AdaptiveCurlRange(index, angleDeg, nowUtc);
                _imuCurl[index] = Math.Clamp(angleDeg / Math.Max(_imuCurlRangeDeg[index], 10.0), 0.0, 1.0);
                _imuCurlRawDeg[index] = angleDeg;
                LogImuDiag(index, $"adaptive curl={_imuCurl[index]:F3} angle={angleDeg:F1} range={_imuCurlRangeDeg[index]:F1}");
            }
            else
            {
                // 没有校准数据时按"离静止基线的角度"算，正负都算弯曲（IMU 安装方向不定）
                var curlCorrected = Math.Clamp(Math.Abs(curl - _imuCurlBaseline[index]), 0.0, 95.0);
                _imuCurl[index] = curlCorrected / 95.0;
                _imuCurlRawDeg[index] = curl - _imuCurlBaseline[index];
                LogImuDiag(index, $"auto f{finger} curl={_imuCurl[index]:F3} raw={curl:F1} base={_imuCurlBaseline[index]:F1}");
            }
        }

        if (_imuYawCalibrationDirty && _imuCalibration is not null
            && (nowUtc - _imuYawCalibrationSaveUtc).TotalSeconds > 20.0)
        {
            _imuYawCalibrationSaveUtc = nowUtc;
            _imuYawCalibrationDirty = false;
            try
            {
                OpenFinger.Control.Core.ImuCalibrationStore.Save(_imuCalibration);
            }
            catch
            {
                // 存盘失败不影响运行
            }
        }

        ApplyImuDeadzone();
        SmoothImuOutputs();
        // IMU 页的 3D 预览与输出摘要已移除，这里不再推送
    }

    private readonly DateTime[] _lastImuDiagUtc = new DateTime[5];

    // ── 手柄姿态（OpenVR） ──
    // 手柄绑在小臂末端时可作为手背参考：光学 6DoF 没有 yaw 漂移。
    // 初始化失败时静默降级，卡片显示原因，不影响 IMU 主流程。
    private OpenFinger.Control.Core.VrControllerReader? _vrControllerReader;
    private bool _vrControllerInitTried;
    private DateTime _vrControllerNextInitUtc = DateTime.MinValue;
    private DateTime _vrControllerLastPollUtc = DateTime.MinValue;

    /// <summary>最近一帧的手背姿态是否来自真实手柄（用于诊断显示）。</summary>
    private bool _imuHandFromController;

    /// <summary>手背 IMU 的 yaw 漂移抑制（静止锁定 + 缓慢拉回）。</summary>
    private readonly OpenFinger.Control.Core.YawDriftSuppressor _yawDriftSuppressor = new();

    /// <summary>
    /// 每指「掌指相对角速度零偏观测器」（机制 2）。
    /// 替代只作用于手背的 YawDriftSuppressor：在 rel = conj(hand) ⊗ finger 坐标系里
    /// 观测每根手指相对手掌的角速度零偏，手掌整体转动（共模）不会污染它。
    /// </summary>
    private readonly OpenFinger.Control.Core.RelativeRateZeroBiasSet _relativeRateBias = new();

    /// <summary>
    /// 每指输出信号调理器（机制 3）：两级 EMA 二阶低通 + 带迟滞死区。
    /// 替代原来散落的 _imuCurlSmoothed / 自适应 alpha / 简单死区逻辑。
    /// </summary>
    private readonly OpenFinger.Control.Core.FingerSignalConditionerSet _signalConditioner = new();

    /// <summary>机制 2/3 是否启用（可在诊断页关闭以回退旧行为对比）。</summary>
    private bool _useSignalConditioner = true;
    private bool _useRelativeRateBias = true;

    /// <summary>
    /// 机制 1（每指独立 joint_alignment）运行时开关，默认关闭。
    /// 我们的插值管线已用每指独立的 Ref + 学习弯曲轴承担了「对齐到参考坐标系」的角色，
    /// 再叠加 joint_alignment 会造成二次校正。默认关，仅在校准/对比时按需打开。
    /// </summary>
    private bool _useJointAlignment = false;

    /// <summary>
    /// 用当前弯曲量做正向运动学，算出五指指尖的 3D 位置。
    ///
    /// 注意：这里**不用加速度计积分**。加速度二次积分的误差 ∝ t²，
    /// BMI160 零偏 2 mg 时静止 1 秒就漂 5 cm，而手指总长只有 8 cm，
    /// 完全不可用（实测见 .codex_temp/pos_drift_sim.py）。
    ///
    /// 正向运动学只需要姿态：指尖 = 指根 + Σ(骨长 × 各节方向)，
    /// 方向由弯曲角决定，弯曲角来自 IMU 姿态（可观测、不漂移）。
    /// </summary>
    private IReadOnlyList<OpenFinger.Control.Preview.FingerKinematics.FingerResult> BuildFingerTipResults()
    {
        var curls = new float[5];
        for (var i = 0; i < 5; i++)
        {
            curls[i] = (float)Math.Clamp(_imuCurl[i], 0.0, 1.0);
        }

        var right = !IsLeftSide(ResolveImuHandSide());
        return OpenFinger.Control.Preview.FingerKinematics.Compute(right, curls, null);
    }

    /// <summary>
    /// 判断整只手是否接近伸直（所有手指 curl 都很小）。
    /// 用于决定要不要做 yaw 漂移校正：手指在弯曲说明手在活动，不该校正。
    /// </summary>
    private bool IsHandNearlyStraight()
    {
        var straight = true;
        for (var i = 0; i < 5; i++)
        {
            if (_imuCurl[i] > 0.15)
            {
                straight = false;
                break;
            }
        }

        return straight;
    }

    /// <summary>
    /// 刷新「手柄姿态」卡片。首次调用尝试初始化 OpenVR；
    /// 失败后每 10 秒重试一次（SteamVR 可能稍后才启动）。
    /// </summary>
    private void UpdateVrControllerCard(DateTime nowUtc)
    {
        if (ImuPageView is null)
        {
            return;
        }

        // 限速：卡片 10Hz 足够，不必跟 IMU 同频
        if ((nowUtc - _vrControllerLastPollUtc).TotalMilliseconds < 100.0)
        {
            return;
        }

        _vrControllerLastPollUtc = nowUtc;

        if (_vrControllerReader is null)
        {
            _vrControllerReader = new OpenFinger.Control.Core.VrControllerReader();
        }

        if (!_vrControllerReader.IsAvailable)
        {
            // 未就绪：按 10 秒间隔重试初始化，避免每帧都打 OpenVR
            if (nowUtc >= _vrControllerNextInitUtc)
            {
                _vrControllerNextInitUtc = nowUtc.AddSeconds(10);
                _vrControllerInitTried = true;
                _vrControllerReader.TryInitialize();
            }

            var reason = _vrControllerReader.LastError;
            var status = string.IsNullOrEmpty(reason)
                ? "检测中…"
                : _vrControllerInitTried ? $"未就绪：{reason}" : "等待检测…";

            ImuPageView.UpdateVrController(
                status,
                (false, 0, 0, 0, 1, 0, 0, 0, "无数据"),
                (false, 0, 0, 0, 1, 0, 0, 0, "无数据"));
            return;
        }

        var (left, right) = _vrControllerReader.ReadPoses();

        var leftValid = left.Valid;
        var rightValid = right.Valid;
        var statusText = leftValid || rightValid
            ? $"已连接（{(leftValid && rightValid ? "左右手" : leftValid ? "左手" : "右手")}）"
            : "已连接，但手柄无有效姿态";

        // 标出当前手背姿态的实际来源，方便确认替代是否生效
        if (leftValid || rightValid)
        {
            statusText += _imuHandFromController ? " · 手背用光学" : " · 手背用 IMU";
        }

        ImuPageView.UpdateVrController(
            statusText,
            (left.Valid, left.X, left.Y, left.Z, left.Qw, left.Qx, left.Qy, left.Qz, left.TrackingState),
            (right.Valid, right.X, right.Y, right.Z, right.Qw, right.Qx, right.Qy, right.Qz, right.TrackingState));
    }

    // 角度连续性展开用的上一帧状态
    private readonly double[] _imuAnglePrev = new double[5];
    private readonly bool[] _imuAnglePrevValid = new bool[5];
    private readonly DateTime[] _imuAnglePrevUtc = new DateTime[5];

    /// <summary>
    /// 把单帧的 (-180°, 180°] 角度按帧间连续性展开成「真实累计角度」。
    ///
    /// 为什么需要：IMU 装在指中时，握拳累计 MCP+PIP 约 170°~200°。
    /// 四元数只能把旋转表示成 ≤180°，超过就折叠成 360-θ：
    /// 弯到 190° 会读成 170°，再弯反而更小 —— 也就是「越弯越直」。
    ///
    /// 手指在 50Hz 下每帧最多转几度，所以每帧选「离上一帧最近的等价角」
    /// 就能把折叠还原，得到 0→200° 的单调曲线。
    /// </summary>
    private double UnwrapImuAngle(int finger, double signedDeg, DateTime nowUtc)
    {
        if (finger < 0 || finger >= _imuAnglePrev.Length)
        {
            return signedDeg;
        }

        if (!_imuAnglePrevValid[finger])
        {
            _imuAnglePrevValid[finger] = true;
            _imuAnglePrev[finger] = signedDeg;
            _imuAnglePrevUtc[finger] = nowUtc;
            return signedDeg;
        }

        var prev = _imuAnglePrev[finger];
        var value = signedDeg;

        // 选离上一帧最近的等价角（加/减 360° 的整数倍）
        while (value - prev > 180.0)
        {
            value -= 360.0;
        }

        while (value - prev < -180.0)
        {
            value += 360.0;
        }

        // 防"卡圈"：手指从接近 180° 快速回到 0° 时，"最近的等价角"会选中 360°，
        // 之后就一直稳定在 360（实测出现过 raw=0 / unw=360，手指伸直却显示全弯）。
        // 这里把错误分支丢掉，直接用原始值重新锚定：
        //   1) 展开值超出物理可能的弯曲范围；
        //   2) 原始角度已回到伸直附近，累计值却还很大。
        if (Math.Abs(value) > 300.0
            || (Math.Abs(signedDeg) < 20.0 && Math.Abs(value) > 90.0))
        {
            value = signedDeg;
        }

        // 夹在物理合理范围（手指累计弯曲不会超过约 270°）
        value = Math.Clamp(value, -270.0, 270.0);

        _imuAnglePrev[finger] = value;
        _imuAnglePrevUtc[finger] = nowUtc;
        return value;
    }

    /// <summary>IMU 数据断了就清掉展开状态，恢复时重新锚定。</summary>
    private void ResetImuAngleUnwrap(int finger)
    {
        if (finger < 0 || finger >= _imuAnglePrevValid.Length)
        {
            return;
        }

        _imuAnglePrevValid[finger] = false;
    }

    /// <summary>相邻两帧间隔超过此值（秒）时不更新 yaw 偏置估计。</summary>
    private const double ImuRelativeMaxGapSeconds = 0.5;

    /// <summary>在线 yaw 偏置估计的候选旋转门限（度 / 轴分量）。</summary>
    private const double ImuYawMinHandStepDeg = 1.0;
    private const double ImuYawMaxHandStepDeg = 60.0;
    private const double ImuYawMinAxisHorizontal = 0.25;
    private const double ImuYawMaxAxisZTolerance = 0.10;
    private const double ImuYawCandidateDecay = 0.98;

    private static double NormalizeRad(double angle)
    {
        while (angle > Math.PI)
        {
            angle -= Math.PI * 2.0;
        }

        while (angle <= -Math.PI)
        {
            angle += Math.PI * 2.0;
        }

        return angle;
    }

    private static bool TryGetRotationAxis(
        System.Windows.Media.Media3D.Quaternion q,
        out double angleDeg,
        out System.Windows.Media.Media3D.Vector3D axis)
    {
        angleDeg = 0.0;
        axis = new System.Windows.Media.Media3D.Vector3D(0, 0, 0);

        var norm = Math.Sqrt((q.W * q.W) + (q.X * q.X) + (q.Y * q.Y) + (q.Z * q.Z));
        if (!double.IsFinite(norm) || norm < 1e-9)
        {
            return false;
        }

        var w = q.W / norm;
        var x = q.X / norm;
        var y = q.Y / norm;
        var z = q.Z / norm;
        if (w < 0.0)
        {
            w = -w;
            x = -x;
            y = -y;
            z = -z;
        }

        var vectorLength = Math.Sqrt((x * x) + (y * y) + (z * z));
        if (vectorLength < 1e-9)
        {
            return false;
        }

        angleDeg = 2.0 * Math.Atan2(vectorLength, w) * 180.0 / Math.PI;
        axis = new System.Windows.Media.Media3D.Vector3D(x / vectorLength, y / vectorLength, z / vectorLength);
        return true;
    }

    /// <summary>
    /// 用「刚体同步转动」时的世界增量旋转解算手指 IMU 相对手背 IMU 的固定 yaw 偏置 ψ：
    /// 手指没有相对手背运动时，两颗 IMU 的世界系增量旋转只差一个绕世界 Z 的 yaw：
    ///   B = conj(Rz(ψ)) ⊗ A ⊗ Rz(ψ)
    /// 因此把 B 的旋转轴绕 Z 转到 A 的旋转轴所需的偏置就是候选 ψ。
    /// 门限要求两轴倾角一致、旋转角接近、轴向有足够水平分量；这样真实弯指（两轴不再一致）
    /// 不会被误当成刚体转动。只使用帧间变化，不需要手指保持伸直，也不依赖当前 ψ。
    /// </summary>
    private void UpdateImuYawEstimate(
        int index,
        System.Windows.Media.Media3D.Quaternion handRaw,
        System.Windows.Media.Media3D.Quaternion fingerAligned,
        DateTime nowUtc)
    {
        var dt = (nowUtc - _imuYawPrevUtc[index]).TotalSeconds;
        var canCompare = _imuYawPrevValid[index]
                         && !_imuYawPrevHandFromController[index]
                         && dt > 0.0
                         && dt <= ImuRelativeMaxGapSeconds;

        if (canCompare)
        {
            var handDelta = MultiplyQuat(handRaw, ConjugateQuat(_imuYawPrevHand[index]));
            if (TryGetRotationAxis(handDelta, out var handAngleDeg, out var handAxis)
                && handAngleDeg >= ImuYawMinHandStepDeg
                && handAngleDeg <= ImuYawMaxHandStepDeg)
            {
                var fingerDelta = MultiplyQuat(fingerAligned, ConjugateQuat(_imuYawPrevFinger[index]));
                if (TryGetRotationAxis(fingerDelta, out var fingerAngleDeg, out var fingerAxis)
                    && Math.Abs(handAngleDeg - fingerAngleDeg) <= Math.Max(0.8, handAngleDeg * 0.15)
                    && Math.Abs(handAxis.Z - fingerAxis.Z) <= ImuYawMaxAxisZTolerance
                    && Math.Sqrt((handAxis.X * handAxis.X) + (handAxis.Y * handAxis.Y)) >= ImuYawMinAxisHorizontal
                    && Math.Sqrt((fingerAxis.X * fingerAxis.X) + (fingerAxis.Y * fingerAxis.Y)) >= ImuYawMinAxisHorizontal)
                {
                    var candidate = NormalizeRad(
                        Math.Atan2(handAxis.Y, handAxis.X) - Math.Atan2(fingerAxis.Y, fingerAxis.X));

                    // 圆向量指数滑动平均：候选落在 -π/π 边界也不会跳变
                    _imuYawAccCos[index] = (_imuYawAccCos[index] * ImuYawCandidateDecay) + Math.Cos(candidate);
                    _imuYawAccSin[index] = (_imuYawAccSin[index] * ImuYawCandidateDecay) + Math.Sin(candidate);
                    if (Math.Abs(_imuYawAccCos[index]) + Math.Abs(_imuYawAccSin[index]) > 1e-6)
                    {
                        var newOffset = Math.Atan2(_imuYawAccSin[index], _imuYawAccCos[index]);
                        var oldOffset = _imuYawOffsetRad[index];
                        if (Math.Abs(NormalizeRad(newOffset - oldOffset)) > 1e-6)
                        {
                            _imuYawOffsetRad[index] = newOffset;
                            var entry = GetFingerCalibration(index);
                            if (entry is not null && entry.HasRefHand)
                            {
                                TransformCalibrationYawOffset(entry, oldOffset, newOffset);
                            }
                        }
                    }
                }
            }
        }

        _imuYawPrevHand[index] = handRaw;
        _imuYawPrevFinger[index] = fingerAligned;
        _imuYawPrevHandFromController[index] = false;
        _imuYawPrevUtc[index] = nowUtc;
        _imuYawPrevValid[index] = true;
    }

    /// <summary>
    /// ψ 变化后，把存档里基于旧 ψ 的参考姿态 Ref 搬到新 ψ 的坐标系：
    ///   Ref(ψ2) = [conj(H_ref) ⊗ Rz(ψ2-ψ1) ⊗ H_ref] ⊗ Ref(ψ1)
    /// H_ref 是建立该参考姿态时的手背原始姿态（校准时保存）。
    /// 弯曲轴/张开轴表达在「相对 Ref」坐标系里，参考位姿与实时姿态同时左乘同一个
    /// 变换时两者抵消，所以这里不改轴，只搬 Ref。
    /// </summary>
    private void TransformCalibrationYawOffset(
        OpenFinger.Control.Core.ImuFingerCalibration entry,
        double oldOffsetRad,
        double newOffsetRad)
    {
        var delta = NormalizeRad(newOffsetRad - oldOffsetRad);
        if (Math.Abs(delta) < 1e-9)
        {
            return;
        }

        var hRef = MakeQuat(entry.RefHandW, entry.RefHandX, entry.RefHandY, entry.RefHandZ);
        var hNorm = Math.Sqrt((hRef.W * hRef.W) + (hRef.X * hRef.X) + (hRef.Y * hRef.Y) + (hRef.Z * hRef.Z));
        if (!double.IsFinite(hNorm) || hNorm < 1e-9)
        {
            return;
        }

        hRef = MakeQuat(hRef.W / hNorm, hRef.X / hNorm, hRef.Y / hNorm, hRef.Z / hNorm);
        var rz = MakeQuat(Math.Cos(delta * 0.5), 0.0, 0.0, Math.Sin(delta * 0.5));
        var d = MultiplyQuat(MultiplyQuat(ConjugateQuat(hRef), rz), hRef);
        var dNorm = Math.Sqrt((d.W * d.W) + (d.X * d.X) + (d.Y * d.Y) + (d.Z * d.Z));
        if (!double.IsFinite(dNorm) || dNorm < 1e-9)
        {
            return;
        }

        d = MakeQuat(d.W / dNorm, d.X / dNorm, d.Y / dNorm, d.Z / dNorm);
        var oldRef = MakeQuat(entry.RefW, entry.RefX, entry.RefY, entry.RefZ);
        oldRef.Normalize();
        var newRef = MultiplyQuat(d, oldRef);
        var newNorm = Math.Sqrt((newRef.W * newRef.W) + (newRef.X * newRef.X)
                                + (newRef.Y * newRef.Y) + (newRef.Z * newRef.Z));
        if (!double.IsFinite(newNorm) || newNorm < 1e-9)
        {
            return;
        }

        newRef = MakeQuat(newRef.W / newNorm, newRef.X / newNorm, newRef.Y / newNorm, newRef.Z / newNorm);
        entry.RefW = newRef.W;
        entry.RefX = newRef.X;
        entry.RefY = newRef.Y;
        entry.RefZ = newRef.Z;
        entry.YawBiasDeg = newOffsetRad * 180.0 / Math.PI;
        _imuYawCalibrationDirty = true;
    }

    /// <summary>
    /// 更新「手指相对手背」姿态：
    ///   rel = conj(hand) ⊗ Rz(ψ) ⊗ finger
    /// ψ 为每指在线估计的 6 轴 IMU 世界 yaw 偏置（见 UpdateImuYawEstimate）。
    /// 未启用补偿（旧校准没有 RefHand）时 ψ 强制为 0，行为与原实现一致。
    /// </summary>
    private System.Windows.Media.Media3D.Quaternion UpdateImuRelativeQuat(
        int index,
        System.Windows.Media.Media3D.Quaternion handRaw,
        System.Windows.Media.Media3D.Quaternion fingerAligned,
        bool handFromController,
        DateTime nowUtc,
        System.Windows.Media.Media3D.Quaternion handImuRaw,
        System.Windows.Media.Media3D.Quaternion fingerRaw,
        bool handImuFresh)
    {
        handRaw.Normalize();
        fingerAligned.Normalize();

        if (index < 0 || index >= _imuYawOffsetRad.Length)
        {
            var relFallback = MultiplyQuat(ConjugateQuat(handRaw), fingerAligned);
            relFallback.Normalize();
            return relFallback;
        }

        var entry = GetFingerCalibration(index);

        // 方案 2：v9 校准带物理安装旋转 Mount，且手背 IMU 在线时用陀螺差分积分。
        if (entry is { HasMount: true } && handImuFresh)
        {
            return UpdateGyroRelativeRuntime(index, entry, handImuRaw, fingerRaw, nowUtc);
        }

        var compensationReady = entry is null || entry.HasRefHand;
        if (!compensationReady)
        {
            _imuYawOffsetRad[index] = 0.0;
        }
        else if (!handFromController)
        {
            UpdateImuYawEstimate(index, handRaw, fingerAligned, nowUtc);
        }

        var psi = compensationReady ? _imuYawOffsetRad[index] : 0.0;
        var fingerCompensated = fingerAligned;
        if (Math.Abs(psi) > 1e-9)
        {
            var yawCorrection = MakeQuat(Math.Cos(psi * 0.5), 0.0, 0.0, Math.Sin(psi * 0.5));
            fingerCompensated = MultiplyQuat(yawCorrection, fingerAligned);
            fingerCompensated.Normalize();
        }

        var rel = MultiplyQuat(ConjugateQuat(handRaw), fingerCompensated);
        var norm = Math.Sqrt((rel.W * rel.W) + (rel.X * rel.X) + (rel.Y * rel.Y) + (rel.Z * rel.Z));
        if (!double.IsFinite(norm) || norm < 1e-9)
        {
            return System.Windows.Media.Media3D.Quaternion.Identity;
        }

        return MakeQuat(rel.W / norm, rel.X / norm, rel.Y / norm, rel.Z / norm);
    }

    /// <summary>
    /// 方案 2 运行时：读取陀螺积分状态，做静止慢速绝对融合与伸直时 ψ 跟踪。
    ///   rAbs = conj(handIMU) ⊗ Rz(ψ) ⊗ fingerIMU
    /// 只在两路陀螺接近静止、加速度幅值接近 1g 且持续 0.25s 后才慢速融合，
    /// 避免平移/快速翻转时的加速度修正误差被写进相对姿态。
    /// </summary>
    private System.Windows.Media.Media3D.Quaternion UpdateGyroRelativeRuntime(
        int index,
        OpenFinger.Control.Core.ImuFingerCalibration entry,
        System.Windows.Media.Media3D.Quaternion handImuRaw,
        System.Windows.Media.Media3D.Quaternion fingerRaw,
        DateTime nowUtc)
    {
        handImuRaw.Normalize();
        fingerRaw.Normalize();

        double gx0, gy0, gz0, gx1, gy1, gz1, am0, am1;
        bool gyroOk0, gyroOk1;
        lock (_quatLock)
        {
            gx0 = _quatGx[0]; gy0 = _quatGy[0]; gz0 = _quatGz[0];
            am0 = _quatAccMag[0]; gyroOk0 = _quatGyroValid[0];
            var ch = index + 1;
            gx1 = _quatGx[ch]; gy1 = _quatGy[ch]; gz1 = _quatGz[ch];
            am1 = _quatAccMag[ch]; gyroOk1 = _quatGyroValid[ch];
        }

        lock (_imuGyroLock)
        {
            var psi = entry.YawBiasDeg * Math.PI / 180.0;
            var rz = MakeQuat(Math.Cos(psi * 0.5), 0.0, 0.0, Math.Sin(psi * 0.5));
            var rAbs = NormalizeQuatOrDefault(
                MultiplyQuat(MultiplyQuat(ConjugateQuat(handImuRaw), rz), fingerRaw),
                System.Windows.Media.Media3D.Quaternion.Identity);

            if (!_imuRelGyroValid[index])
            {
                _imuRelGyro[index] = rAbs;
                _imuRelGyroValid[index] = true;
                _imuFusionStillSec[index] = 0.0;
                _imuFusionLastUtc[index] = nowUtc;
                return rAbs;
            }

            var rel = _imuRelGyro[index];
            var dt = _imuFusionLastUtc[index] == DateTime.MinValue
                ? 0.033
                : Math.Clamp((nowUtc - _imuFusionLastUtc[index]).TotalSeconds, 0.001, 0.1);
            _imuFusionLastUtc[index] = nowUtc;

            var handRate = Math.Sqrt((gx0 * gx0) + (gy0 * gy0) + (gz0 * gz0));
            var fingerRate = Math.Sqrt((gx1 * gx1) + (gy1 * gy1) + (gz1 * gz1));
            var quiet = gyroOk0 && gyroOk1
                        && handRate < 0.15 && fingerRate < 0.15
                        && Math.Abs(am0 - 1.0) < 0.08 && Math.Abs(am1 - 1.0) < 0.08;
            if (quiet)
            {
                _imuFusionStillSec[index] += dt;
            }
            else
            {
                _imuFusionStillSec[index] = 0.0;
            }

            if (_imuFusionStillSec[index] >= 0.25)
            {
                // 只有「静止 + 接近伸直」时才做绝对姿态校正：
                //   1) 伸直时用 q_h ⊗ R_m ⊗ q_f^-1 跟踪 ψ 慢漂；
                //   2) 再把陀螺积分结果缓慢拉向绝对相对姿态，吸收陀螺零偏残差。
                // 弯指静止时不做校正，避免 ψ 残差在非校准手姿下被烘焙成假弯曲。
                var reference = MakeQuat(entry.RefW, entry.RefX, entry.RefY, entry.RefZ);
                reference.Normalize();
                var toRef = MultiplyQuat(ConjugateQuat(reference), rel);
                var totalDeg = 2.0 * Math.Acos(Math.Clamp(Math.Abs(toRef.W), 0.0, 1.0)) * 180.0 / Math.PI;
                if (totalDeg < 12.0 && entry.HasMount)
                {
                    var mount = MakeQuat(entry.MountW, entry.MountX, entry.MountY, entry.MountZ);
                    mount.Normalize();
                    var cObs = MultiplyQuat(MultiplyQuat(handImuRaw, mount), ConjugateQuat(fingerRaw));
                    cObs = NormalizeQuatOrDefault(cObs, System.Windows.Media.Media3D.Quaternion.Identity);
                    var psiObs = YawDegrees(cObs) * Math.PI / 180.0;
                    var kPsi = 1.0 - Math.Exp(-dt / 1.5);
                    var newPsi = NormalizeRad(psi + (NormalizeRad(psiObs - psi) * kPsi));
                    if (Math.Abs(NormalizeRad(newPsi - psi)) > 1e-7)
                    {
                        entry.YawBiasDeg = newPsi * 180.0 / Math.PI;
                        _imuYawOffsetRad[index] = newPsi;
                        _imuYawCalibrationDirty = true;
                        psi = newPsi;
                        rz = MakeQuat(Math.Cos(psi * 0.5), 0.0, 0.0, Math.Sin(psi * 0.5));
                        rAbs = NormalizeQuatOrDefault(
                            MultiplyQuat(MultiplyQuat(ConjugateQuat(handImuRaw), rz), fingerRaw),
                            rAbs);
                    }

                    // 慢速融合：吸收陀螺零偏残差造成的积分漂移
                    var kFusion = 1.0 - Math.Exp(-dt / 2.0);
                    var target = QuaternionDot(rel, rAbs) < 0.0
                        ? new System.Windows.Media.Media3D.Quaternion(-rAbs.X, -rAbs.Y, -rAbs.Z, -rAbs.W)
                        : rAbs;
                    var blended = MakeQuat(
                        rel.W + ((target.W - rel.W) * kFusion),
                        rel.X + ((target.X - rel.X) * kFusion),
                        rel.Y + ((target.Y - rel.Y) * kFusion),
                        rel.Z + ((target.Z - rel.Z) * kFusion));
                    rel = NormalizeQuatOrDefault(blended, rel);
                    _imuRelGyro[index] = rel;
                }
            }

            return rel;
        }
    }

    /// <summary>清掉某指的陀螺积分状态；下一帧用绝对相对姿态重新初始化。</summary>
    private void ResetImuGyroRelState(int finger)
    {
        if (finger < 0 || finger >= _imuRelGyroValid.Length)
        {
            return;
        }

        lock (_imuGyroLock)
        {
            _imuRelGyroValid[finger] = false;
            _imuFusionStillSec[finger] = 0.0;
            _imuFusionLastUtc[finger] = DateTime.MinValue;
            _imuGyroAngleValid[finger] = false;
            _imuBendDeg[finger] = 0.0;
            _imuSplayDeg[finger] = 0.0;
            _imuTiltDeg[finger] = 0.0;
            _imuSplayTiltDeg[finger] = 0.0;
        }
    }

    /// <summary>清掉某指的帧间 yaw 估计状态（保留已学到的 ψ 偏置）。</summary>
    private void ResetImuYawFrameState(int finger)
    {
        if (finger < 0 || finger >= _imuYawPrevValid.Length)
        {
            return;
        }

        _imuYawPrevValid[finger] = false;
        _imuYawPrevUtc[finger] = DateTime.MinValue;
    }

    /// <summary>清空逐帧 yaw 估计轨迹/累加器，并把当前 ψ 设为指定值（校准/加载时用）。</summary>
    private void ResetImuYawEstimator(int finger, double offsetRad, bool seedAccumulator)
    {
        if (finger < 0 || finger >= _imuYawOffsetRad.Length)
        {
            return;
        }

        _imuYawOffsetRad[finger] = offsetRad;
        _imuYawPrevValid[finger] = false;
        _imuYawPrevUtc[finger] = DateTime.MinValue;
        if (seedAccumulator)
        {
            _imuYawAccCos[finger] = Math.Cos(offsetRad) * 10.0;
            _imuYawAccSin[finger] = Math.Sin(offsetRad) * 10.0;
        }
        else
        {
            _imuYawAccCos[finger] = 0.0;
            _imuYawAccSin[finger] = 0.0;
        }
    }

    /// <summary>从已加载的校准存档恢复每指 yaw 偏置估计（存档里 YawBiasDeg 与 Ref 同一坐标系）。</summary>
    private void InitializeImuYawOffsetsFromCalibration()
    {
        for (var i = 0; i < 5; i++)
        {
            var entry = GetFingerCalibration(i);
            var hasPsi = entry is not null && (entry.HasMount || entry.HasRefHand);
            var offsetRad = hasPsi
                ? entry!.YawBiasDeg * Math.PI / 180.0
                : 0.0;
            ResetImuYawEstimator(i, offsetRad, seedAccumulator: hasPsi && Math.Abs(offsetRad) > 1e-4);
            ResetImuGyroRelState(i);
        }
    }

    /// <summary>完整重新校准后：旧路径 ψ 归零；v9 路径保留校准里解出的 ψ。</summary>
    private void ResetImuYawOffsetsAfterCalibration()
    {
        for (var i = 0; i < 5; i++)
        {
            var entry = GetFingerCalibration(i);
            var offsetRad = entry is { HasMount: true }
                ? entry.YawBiasDeg * Math.PI / 180.0
                : 0.0;
            ResetImuYawEstimator(i, offsetRad, seedAccumulator: entry is { HasMount: true } && Math.Abs(offsetRad) > 1e-4);
            ResetImuGyroRelState(i);
        }

        _imuYawCalibrationDirty = false;
        _imuYawCalibrationSaveUtc = DateTime.MinValue;
    }

    /// <summary>
    /// 校准/归零后清掉所有弯曲相关的运行状态。
    /// 同时开启一个短暂的高频诊断窗口，打印接下来 40 帧的原始角度 ——
    /// 只有这样才能确定"校准完就弯"到底是采样错、还是漂移、还是别的 bug。
    /// </summary>
    private int _imuDiagBurstFrames;
    private void ResetImuCurlRuntime()
    {
        _imuDiagBurstFrames = 40;

        // 机制 2/3：归零时清掉相对角速度零偏估计和两级 EMA 状态，
        // 否则校准期间积累的 bias / 滤波历史会让刚校准完的手指显示成弯曲。
        _relativeRateBias.ResetAll();
        _imuSmoothPrimed = false;
        _imuSmoothUtc = DateTime.MinValue;

        for (var i = 0; i < 5; i++)
        {
            ResetImuAngleUnwrap(i);
            ResetImuYawFrameState(i);
            ResetImuGyroRelState(i);
            _imuCurlRangeDeg[i] = 0.0;          // 下次 AdaptiveCurlRange 会重新播种 120°
            _imuCurlRangeUtc[i] = DateTime.MinValue;
            _imuCurlBaselineSamples[i] = 0;
            _imuCurlBaseline[i] = 0.0;
            _imuCurl[i] = 0.0;
            _imuSplay[i] = 0.0;
            _imuSplayBaselineReady[i] = false;
            _imuSplayBaseline[i] = 0.0;
            _signalConditioner.ResetFinger(i, 0.0, 0.0);
        }
    }

    /// <summary>
    /// 高频诊断：正常按 2 秒节流；若处于 burst 窗口则每帧都写，
    /// 用来观察校准/归零后最初几十帧的真实数值。
    /// </summary>
    private void LogImuBurst(int finger, string message)
    {
        if (_imuDiagBurstFrames <= 0)
        {
            return;
        }

        try
        {
            var path = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "OpenFinger",
                "preview_debug.log");
            System.IO.File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} BURST {message}{Environment.NewLine}");
        }
        catch
        {
        }

        if (finger == 4)
        {
            _imuDiagBurstFrames--;
        }
    }

    // 自动重锚的节流状态
    private readonly DateTime[] _imuReanchorUtc = new DateTime[5];
    private DateTime _imuReanchorSaveUtc = DateTime.MinValue;

    /// <summary>
    /// 更换伸直参考姿态（归零 / 自动重锚）时，同步把弯曲轴和张开轴搬到新参考坐标系。
    ///
    /// 推导：新参考 R1、旧参考 R0，D = conj(R1) ⊗ R0，则
    ///   rel_new = conj(R1) ⊗ rel = D ⊗ (conj(R0) ⊗ rel) = D ⊗ rel_old
    /// 同一物理旋转在新坐标系里的轴 = D ⊗ axis_old（用四元数 D 旋转该向量）。
    /// 只改 Ref 不搬轴，投影会随 D 越来越小甚至归零 ——
    /// 这是"归零后手指不弯 / 越弯越直 / 重锚后轴与实测轴垂直"的根因。
    /// </summary>
    private static void RebaseReference(
        OpenFinger.Control.Core.ImuFingerCalibration entry,
        System.Windows.Media.Media3D.Quaternion newReference)
    {
        var oldReference = MakeQuat(entry.RefW, entry.RefX, entry.RefY, entry.RefZ);
        oldReference.Normalize();
        newReference.Normalize();

        if ((newReference.W * newReference.W) + (newReference.X * newReference.X)
            + (newReference.Y * newReference.Y) + (newReference.Z * newReference.Z) < 1e-9)
        {
            return;
        }

        var delta = MultiplyQuat(ConjugateQuat(newReference), oldReference);

        if (entry.HasBendAxis)
        {
            var axis = RotateVector(delta, new System.Windows.Media.Media3D.Vector3D(
                entry.AxisX, entry.AxisY, entry.AxisZ));
            axis.Normalize();
            entry.AxisX = axis.X;
            entry.AxisY = axis.Y;
            entry.AxisZ = axis.Z;
        }

        if (entry.HasSplayAxis)
        {
            var axis = RotateVector(delta, new System.Windows.Media.Media3D.Vector3D(
                entry.SplayAxisX, entry.SplayAxisY, entry.SplayAxisZ));
            axis.Normalize();
            entry.SplayAxisX = axis.X;
            entry.SplayAxisY = axis.Y;
            entry.SplayAxisZ = axis.Z;
        }

        entry.RefW = newReference.W;
        entry.RefX = newReference.X;
        entry.RefY = newReference.Y;
        entry.RefZ = newReference.Z;

        // JointAlign 存的就是 reference；虽然运行时默认不启用，也保持一致
        if (entry.HasJointAlignment)
        {
            entry.JointAlignW = newReference.W;
            entry.JointAlignX = newReference.X;
            entry.JointAlignY = newReference.Y;
            entry.JointAlignZ = newReference.Z;
        }
    }

    /// <summary>用单位四元数旋转三维向量（标准 Hamilton 约定，q 表示旋转）。</summary>
    private static System.Windows.Media.Media3D.Vector3D RotateVector(
        System.Windows.Media.Media3D.Quaternion q,
        System.Windows.Media.Media3D.Vector3D v)
    {
        var u = new System.Windows.Media.Media3D.Vector3D(q.X, q.Y, q.Z);
        var t = 2.0 * System.Windows.Media.Media3D.Vector3D.CrossProduct(u, v);
        return v + (q.W * t) + System.Windows.Media.Media3D.Vector3D.CrossProduct(u, t);
    }

    /// <summary>自动重锚允许的最大"到 Ref 的总旋转角"（度）。</summary>
    private const double ReanchorMaxTotalDeg = 10.0;

    /// <summary>
    /// 静止自动重锚：手指静止、且「总相对角」很小（确实接近伸直）时，把 Ref 缓慢拉向当前 rel。
    ///
    /// 与旧实现的区别：
    ///   1. 判据从"投影后的弯曲量 ≤25°"改成"到 Ref 的总旋转角 ≤10°"。
    ///      投影值在轴偏了的时候也会接近 0，旧判据会把几十上百度的错误姿态当成"伸直"去重锚，
    ///      越重锚轴越偏，形成自锁；总角判据不会被单轴投影误差骗过。
    ///   2. 重锚时通过 RebaseReference 同步搬运 Axis / SplayAxis，
    ///      否则换了参考系但轴留在旧系里，投影会逐渐归零。
    ///   3. 插值前做 q/-q 半球对齐，避免点积为负时 nlerp 绕远路。
    /// </summary>
    private bool AutoReanchorReference(
        int finger,
        System.Windows.Media.Media3D.Quaternion rel,
        DateTime nowUtc,
        System.Windows.Media.Media3D.Quaternion handRaw)
    {
        var entry = GetFingerCalibration(finger);
        if (entry is null)
        {
            return false;
        }

        if (_imuStillSeconds[finger] < 1.2)
        {
            return false;
        }

        var reference = MakeQuat(entry.RefW, entry.RefX, entry.RefY, entry.RefZ);
        reference.Normalize();
        rel.Normalize();

        var toReference = MultiplyQuat(ConjugateQuat(reference), rel);
        var totalDeg = 2.0 * Math.Acos(Math.Clamp(Math.Abs(toReference.W), 0.0, 1.0)) * 180.0 / Math.PI;
        if (totalDeg > ReanchorMaxTotalDeg)
        {
            return false;
        }

        // 每 100ms 最多对齐一次，速率约 3%/次 —— 足够吃掉慢漂移，又不会跟着抖动走
        if ((nowUtc - _imuReanchorUtc[finger]).TotalMilliseconds < 100.0)
        {
            return false;
        }

        _imuReanchorUtc[finger] = nowUtc;

        // 半球对齐：q 与 -q 是同一旋转
        var target = rel;
        if ((reference.W * target.W) + (reference.X * target.X)
            + (reference.Y * target.Y) + (reference.Z * target.Z) < 0.0)
        {
            target = new System.Windows.Media.Media3D.Quaternion(-target.X, -target.Y, -target.Z, -target.W);
        }

        // 单位化插值（k 很小，nlerp 与 slerp 差别可忽略）
        const double k = 0.03;
        var blended = MakeQuat(
            reference.W + ((target.W - reference.W) * k),
            reference.X + ((target.X - reference.X) * k),
            reference.Y + ((target.Y - reference.Y) * k),
            reference.Z + ((target.Z - reference.Z) * k));
        blended.Normalize();

        RebaseReference(entry, blended);

        // 重锚后的 Ref 对应的是「当前手背姿态」下的相对姿态：
        // 记录此刻手背原始姿态，后续 yaw 偏置 ψ 再变化时才能把 Ref 正确搬到新坐标系。
        handRaw.Normalize();
        entry.RefHandW = handRaw.W;
        entry.RefHandX = handRaw.X;
        entry.RefHandY = handRaw.Y;
        entry.RefHandZ = handRaw.Z;
        entry.YawBiasDeg = _imuYawOffsetRad[finger] * 180.0 / Math.PI;
        _imuYawCalibrationDirty = true;

        // 落盘节流：每 20 秒存一次，避免频繁写文件
        if ((nowUtc - _imuReanchorSaveUtc).TotalSeconds > 20.0 && _imuCalibration is not null)
        {
            _imuReanchorSaveUtc = nowUtc;
            try
            {
                OpenFinger.Control.Core.ImuCalibrationStore.Save(_imuCalibration);
            }
            catch
            {
                // 存盘失败不影响运行
            }
        }

        return true;
    }

    /// <summary>
    /// 诊断用：把「当前相对旋转的实际轴」和「校准存下的弯曲轴」一起打出来。
    /// 两者方向差很多时，说明校准时学到的轴和实际弯曲不一致（装歪 / 校准过期）。
    /// </summary>
    private string ImuAxisDiag(OpenFinger.Control.Core.ImuFingerCalibration? entry, System.Windows.Media.Media3D.Quaternion rel)
    {
        if (entry is not { HasBendAxis: true })
        {
            return " axis=no-calib";
        }

        var reference = MakeQuat(entry.RefW, entry.RefX, entry.RefY, entry.RefZ);
        reference.Normalize();
        var relativeToReference = MultiplyQuat(ConjugateQuat(reference), rel);

        var vx = relativeToReference.X;
        var vy = relativeToReference.Y;
        var vz = relativeToReference.Z;
        var len = Math.Sqrt((vx * vx) + (vy * vy) + (vz * vz));
        if (len < 1e-6)
        {
            return " axis=identity";
        }

        vx /= len;
        vy /= len;
        vz /= len;

        var ax = entry.AxisX;
        var ay = entry.AxisY;
        var az = entry.AxisZ;
        var alen = Math.Sqrt((ax * ax) + (ay * ay) + (az * az));
        if (alen > 1e-6)
        {
            ax /= alen;
            ay /= alen;
            az /= alen;
        }

        // 点积接近 ±1 表示实际转动轴与校准轴一致；接近 0 表示完全垂直（轴选错了）
        var dot = (vx * ax) + (vy * ay) + (vz * az);
        return $" live=({vx:F2},{vy:F2},{vz:F2}) calib=({ax:F2},{ay:F2},{az:F2}) dot={dot:F2}";
    }

    /// <summary>
    /// IMU 侧诊断：按手指各自节流（每根手指每 2 秒一条），
    /// 否则循环里 0 号手指总会先占掉节流窗口，其它手指永远打不出来。
    /// </summary>
    private void LogImuDiag(int finger, string message)
    {
        if (finger < 0 || finger >= _lastImuDiagUtc.Length)
        {
            return;
        }

        var now = DateTime.UtcNow;
        if ((now - _lastImuDiagUtc[finger]).TotalSeconds < 2.0)
        {
            return;
        }

        _lastImuDiagUtc[finger] = now;
        try
        {
            var path = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "OpenFinger",
                "preview_debug.log");
            System.IO.File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} IMU {message}{Environment.NewLine}");
        }
        catch
        {
        }
    }

    /// <summary>
    /// 自适应弯曲量程：用一个缓慢回落的峰值作为分母，把角度归一化到 0..1。
    ///
    /// 之前的实现有缺陷：只要 angle >= range*0.92 就按 exp(-0.35) 衰减量程，
    /// 结果是"量程追着当前角度跑"——实测日志里 range 始终等于 angle
    /// （37.4/37.4、67.8/67.8、90.9/89.4），于是 curl 恒为 1.000。
    ///
    /// 现在的策略：
    ///   * 角度超过量程 → 立刻抬高（学习峰值）；
    ///   * 只有角度明显低于峰值（< 75%）时才缓慢下调，每秒最多 1°；
    ///   * 下限不再固定 20°，而是跟随校准的握拳角 FistDeg（至少 40°，约 0.85×FistDeg）：
    ///     固定 20° 时手指伸直后的几度静止抖动会除以 20° 被放大成 0.25~0.65 的假弯曲，
    ///     日志里 9150 条 adaptive 有 2341 条 range=20.0。
    /// </summary>
    private void AdaptiveCurlRange(int finger, double angleDeg, DateTime nowUtc)
    {
        if (finger < 0 || finger >= _imuCurlRangeDeg.Length)
        {
            return;
        }

        angleDeg = Math.Max(0.0, angleDeg);

        // 量程下限：校准测得的握拳角打 85 折，且不低于 40°
        var entry = GetFingerCalibration(finger);
        var minRange = entry is { FistDeg: > 0 }
            ? Math.Max(40.0, entry.FistDeg * 0.85)
            : 40.0;
        minRange = Math.Clamp(minRange, 20.0, 150.0);

        if (_imuCurlRangeDeg[finger] <= 0)
        {
            // 首次种子：宽松的 120°（若校准量程下限更高则用下限），
            // 避免第一帧直接把 curl 算成 1。
            _imuCurlRangeDeg[finger] = Math.Max(120.0, minRange);
            _imuCurlRangeUtc[finger] = nowUtc;
            return;
        }

        var elapsed = Math.Clamp((nowUtc - _imuCurlRangeUtc[finger]).TotalSeconds, 0.0, 1.0);
        _imuCurlRangeUtc[finger] = nowUtc;

        var range = _imuCurlRangeDeg[finger];

        if (angleDeg > range)
        {
            // 抬高：主要学习路径，立即跟上
            range = angleDeg;
        }
        else if (angleDeg < range * 0.75)
        {
            // 下调：只有手指确实回软了才降，且非常慢（1°/s）。
            // 手指保持在量程附近时完全不动它，避免量程被追平导致 curl 恒为 1。
            range -= 1.0 * elapsed;
        }

        _imuCurlRangeDeg[finger] = Math.Clamp(range, minRange, 160.0);
    }

    /// <summary>
    /// 死区已并入 <see cref="SmoothImuOutputs"/> 的两级 EMA 调理器（机制 3），
    /// 这里保留为空以维持原有调用顺序，避免散落多处改动。
    /// </summary>
    private void ApplyImuDeadzone()
    {
        // 死区（带迟滞）已由 _signalConditioner 在两级 EMA 之后统一施加，
        // 不再单独在这里做「小于阈值直接归零」，避免与调理器的迟滞逻辑打架。
    }

    /// <summary>
    /// 对 curl / splay 做信号调理（机制 3）：两级 EMA 二阶低通 + 带迟滞死区。
    ///
    /// 借鉴「智能仿生手」方案，替代原来的单级自适应 EMA + 简单死区：
    ///   - 两级 EMA：第一级快时间常数（12 ms）保响应，第二级慢时间常数（45 ms）压残余抖动，
    ///     级联滚降比单级更陡，同样去抖效果下延迟更小。
    ///   - 死区带迟滞：低于下阈值归零消抖，上下阈值之间保持上次值避免临界跳变，
    ///     且作用在滤波之后的值上，不会吃掉真实的小幅动作。
    ///   - 两级系数都用 1 - exp(-dt / tau)，帧率无关。
    /// </summary>
    private void SmoothImuOutputs()
    {
        var now = DateTime.UtcNow;
        if (!_imuSmoothPrimed)
        {
            _imuSmoothPrimed = true;
            _imuSmoothUtc = now;
            // reset=true 让调理器把内部两级状态同步到当前原始值，避免启动瞬间被旧状态拉偏
            if (_useSignalConditioner)
            {
                _signalConditioner.Filter(_imuCurl, _imuSplay, 0.0, reset: true);
            }

            for (var i = 0; i < _imuCurlSmoothed.Length; i++)
            {
                _imuCurlSmoothed[i] = _imuCurl[i];
                _imuSplaySmoothed[i] = _imuSplay[i];
            }

            return;
        }

        var dt = Math.Clamp((now - _imuSmoothUtc).TotalSeconds, 0.001, 0.25);
        _imuSmoothUtc = now;

        if (_useSignalConditioner)
        {
            // 机制 3：两级 EMA 二阶低通 + 带迟滞死区
            _signalConditioner.Filter(_imuCurl, _imuSplay, dt);
            return;
        }

        // ── 回退：旧的单级自适应 EMA + 简单死区（用于 A/B 对比） ──
        var slowAlpha = 1.0 - Math.Exp(-dt / 0.060);
        var fastAlpha = 1.0 - Math.Exp(-dt / 0.012);
        for (var i = 0; i < _imuCurlSmoothed.Length; i++)
        {
            var curlAlpha = Math.Abs(_imuCurl[i] - _imuCurlSmoothed[i]) > 0.15 ? fastAlpha : slowAlpha;
            var splayAlpha = Math.Abs(_imuSplay[i] - _imuSplaySmoothed[i]) > 0.15 ? fastAlpha : slowAlpha;
            _imuCurlSmoothed[i] += (_imuCurl[i] - _imuCurlSmoothed[i]) * curlAlpha;
            _imuSplaySmoothed[i] += (_imuSplay[i] - _imuSplaySmoothed[i]) * splayAlpha;
            _imuCurl[i] = Math.Abs(_imuCurlSmoothed[i]) < 0.03 ? 0.0 : _imuCurlSmoothed[i];
            _imuSplay[i] = Math.Abs(_imuSplaySmoothed[i]) < 0.05 ? 0.0 : _imuSplaySmoothed[i];
        }
    }

    /// <summary>
    /// 统一四元数构造：外部数据/校准存的是 (w,x,y,z)，而 WPF 的 Quaternion
    /// 构造函数是 (x,y,z,w)。全项目必须通过这个函数构造，避免标量错位。
    /// </summary>
    internal static System.Windows.Media.Media3D.Quaternion MakeQuat(double w, double x, double y, double z)
        => new(x, y, z, w);

    private static System.Windows.Media.Media3D.Quaternion ConjugateQuat(System.Windows.Media.Media3D.Quaternion q)
        => new(-q.X, -q.Y, -q.Z, q.W);   // WPF 构造是 (x,y,z,w)，标量 q.W 保持在末位 —— 正确

    private static System.Windows.Media.Media3D.Quaternion MultiplyQuat(
        System.Windows.Media.Media3D.Quaternion a, System.Windows.Media.Media3D.Quaternion b)
    {
        // 先按标准 (w,x,y,z) 算，再用 MakeQuat 转成 WPF 的 (x,y,z,w)
        var w = a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z;
        var x = a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y;
        var y = a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X;
        var z = a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W;
        return MakeQuat(w, x, y, z);
    }

    /// <summary>取某根手指的有效校准项；没有校准或该指未参与时返回 null。</summary>
    private OpenFinger.Control.Core.ImuFingerCalibration? GetFingerCalibration(int index)
    {
        var calibration = _imuCalibration;
        if (calibration is null || index < 0 || index >= calibration.Fingers.Count)
        {
            return null;
        }

        var entry = calibration.Fingers[index];
        return entry.Valid ? entry : null;
    }

    /// <summary>
    /// 用四元数变化率判断手指是否相对手掌静止，并更新掌指相对角速度零偏观测（机制 2）。
    ///
    /// 关键改动：静止判定从「手指绝对角速度」改为「手指相对手掌的角速度」。
    /// 原来用手背/手指绝对姿态的变化率，手一转就会被误判为「手指在动」，
    /// 导致零偏观测被中断；现在用 rel = conj(hand) ⊗ finger 的变化率，
    /// 手掌整体转动是共模分量，在 rel 里已消掉，只有手指真的相对手掌动了才算动。
    /// 同时喂给零偏观测器，静止时它会把残留的小角速度学成零偏并在后续帧里减掉。
    /// </summary>
    private void UpdateImuStillness(
        int index,
        System.Windows.Media.Media3D.Quaternion q,
        System.Windows.Media.Media3D.Quaternion rel,
        DateTime nowUtc)
    {
        var last = _imuLastQuatUtc[index];
        var dt = (nowUtc - last).TotalSeconds;
        if (last != DateTime.MinValue && dt > 0.001 && dt < 0.5)
        {
            if (_useRelativeRateBias)
            {
                // 机制 2：用掌指相对角速度判定静止 + 零偏观测
                _relativeRateBias[index].Update(rel, nowUtc);
                _imuStillSeconds[index] = _relativeRateBias[index].IsStill
                    ? _imuStillSeconds[index] + dt
                    : 0.0;
            }
            else
            {
                // 回退：原来的绝对姿态变化率判定
                var dot = Math.Abs(QuaternionDot(_imuLastQuat[index], q));
                var angle = 2.0 * Math.Acos(Math.Clamp(dot, 0.0, 1.0));
                var rate = angle / dt;
                _imuStillSeconds[index] = rate < 0.06 ? _imuStillSeconds[index] + dt : 0.0;
            }
        }
        else if (_useRelativeRateBias)
        {
            // 首帧只喂观测器建立基线，不计入静止时长
            _relativeRateBias[index].Update(rel, nowUtc);
        }

        _imuLastQuat[index] = q;
        _imuLastQuatUtc[index] = nowUtc;
    }

    private static double QuaternionDot(
        System.Windows.Media.Media3D.Quaternion a, System.Windows.Media.Media3D.Quaternion b)
        => (a.W * b.W) + (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    private static double PitchDegrees(System.Windows.Media.Media3D.Quaternion q)
    {
        var sinP = Math.Clamp(2 * (q.W * q.Y - q.Z * q.X), -1, 1);
        return Math.Asin(sinP) * 180.0 / Math.PI;
    }

    private static double YawDegrees(System.Windows.Media.Media3D.Quaternion q)
        => Math.Atan2(2 * (q.W * q.Z + q.X * q.Y), 1 - 2 * (q.Y * q.Y + q.Z * q.Z)) * 180.0 / Math.PI;

    private void OnQuatFrameReceived(string sourceIp, int sensorCount)
    {
        _imuSensorCount = sensorCount;
        _imuFrameUtc = DateTime.UtcNow;
    }

    private void OnQuatReceived(string sourceIp, uint seq, uint millis,
        System.Collections.Generic.IReadOnlyList<ImuQuatSample> samples)
    {
        var now = DateTime.UtcNow;
        lock (_quatLock)
        {
            foreach (var sample in samples)
            {
                var channel = sample.Channel;
                if (channel < 0 || channel >= _quatW.Length)
                {
                    continue;
                }

                _quatW[channel] = sample.W;
                _quatX[channel] = sample.X;
                _quatY[channel] = sample.Y;
                _quatZ[channel] = sample.Z;
                _quatGx[channel] = sample.HasGyro ? sample.Gx : 0.0;
                _quatGy[channel] = sample.HasGyro ? sample.Gy : 0.0;
                _quatGz[channel] = sample.HasGyro ? sample.Gz : 0.0;
                _quatAx[channel] = sample.HasAcc ? sample.Ax : 0.0;
                _quatAy[channel] = sample.HasAcc ? sample.Ay : 0.0;
                _quatAz[channel] = sample.HasAcc ? sample.Az : 0.0;
                _quatAccMag[channel] = sample.HasGyro ? sample.AccMag : 0.0;
                _quatGyroValid[channel] = sample.HasGyro;
                _quatAccValid[channel] = sample.HasAcc;
                _quatSeen[channel] = true;
                _quatUpdatedUtc[channel] = now;
            }
        }

        IntegrateImuGyroFrame(seq, millis, samples);
    }

    /// <summary>从旋转向量（轴*角，rad）构造单位四元数，对应 exp(0.5·ω·dt)。</summary>
    private static System.Windows.Media.Media3D.Quaternion QuatFromRotationVector(
        double vx, double vy, double vz)
    {
        var angle = Math.Sqrt((vx * vx) + (vy * vy) + (vz * vz));
        if (angle < 1e-12)
        {
            return System.Windows.Media.Media3D.Quaternion.Identity;
        }

        var half = angle * 0.5;
        var s = Math.Sin(half) / angle;
        return MakeQuat(Math.Cos(half), vx * s, vy * s, vz * s);
    }

    private static System.Windows.Media.Media3D.Quaternion NormalizeQuatOrDefault(
        System.Windows.Media.Media3D.Quaternion q,
        System.Windows.Media.Media3D.Quaternion fallback)
    {
        var norm = Math.Sqrt((q.W * q.W) + (q.X * q.X) + (q.Y * q.Y) + (q.Z * q.Z));
        if (!double.IsFinite(norm) || norm < 1e-9)
        {
            return fallback;
        }

        return MakeQuat(q.W / norm, q.X / norm, q.Y / norm, q.Z / norm);
    }

    /// <summary>
    /// 每帧 IMU 处理（UDP 线程）：
    ///  1) v10 新算法：不用四元数。两颗陀螺角速度分别投影到映射后的关节轴求差，
    ///     积分出弯曲/张开角；两颗加速度计重力方向求相对倾斜角，做初始化和慢速校正。
    ///  2) 旧 v9 兼容：继续维护陀螺差分四元数相对姿态 rel(t)=conj(Δh)⊗rel(t-1)⊗Δf。
    /// </summary>
    private void IntegrateImuGyroFrame(uint seq, uint millis,
        System.Collections.Generic.IReadOnlyList<ImuQuatSample> samples)
    {
        var q = new System.Windows.Media.Media3D.Quaternion[6];
        var hasQ = new bool[6];
        var gx = new double[6];
        var gy = new double[6];
        var gz = new double[6];
        var ax = new double[6];
        var ay = new double[6];
        var az = new double[6];
        var hasGyro = new bool[6];
        var hasAcc = new bool[6];

        foreach (var sample in samples)
        {
            var ch = sample.Channel;
            if (ch < 0 || ch >= 6)
            {
                continue;
            }

            var qq = MakeQuat(sample.W, sample.X, sample.Y, sample.Z);
            var qNorm = Math.Sqrt((qq.W * qq.W) + (qq.X * qq.X) + (qq.Y * qq.Y) + (qq.Z * qq.Z));
            if (double.IsFinite(qNorm) && qNorm > 1e-9)
            {
                q[ch] = MakeQuat(qq.W / qNorm, qq.X / qNorm, qq.Y / qNorm, qq.Z / qNorm);
                hasQ[ch] = true;
            }

            if (sample.HasGyro)
            {
                gx[ch] = sample.Gx;
                gy[ch] = sample.Gy;
                gz[ch] = sample.Gz;
                hasGyro[ch] = true;
            }

            if (sample.HasAcc)
            {
                ax[ch] = sample.Ax;
                ay[ch] = sample.Ay;
                az[ch] = sample.Az;
                hasAcc[ch] = true;
            }
        }

        var configs = System.Threading.Volatile.Read(ref _imuAxisRuntimeConfig);

        lock (_imuGyroLock)
        {
            var dtMs = _imuGyroPrevFrameValid ? (uint)(millis - _imuGyroPrevMillis) : 0u;
            var dt = dtMs * 0.001;
            var havePrev = _imuGyroPrevFrameValid && dtMs > 0 && dtMs <= 500;

            if (!havePrev && _imuGyroPrevFrameValid && dtMs > 500)
            {
                for (var i = 0; i < 5; i++)
                {
                    _imuRelGyroValid[i] = false;
                    _imuFusionStillSec[i] = 0.0;
                    _imuGyroAngleValid[i] = false;
                }
            }

            // ── v10：陀螺投影积分 + 加速度倾斜校正（完全不使用四元数） ──
            if (configs is not null)
            {
                for (var i = 0; i < 5; i++)
                {
                    var cfg = configs[i];
                    if (cfg is null || !hasGyro[0] || !hasGyro[i + 1])
                    {
                        _imuGyroAngleValid[i] = false;
                        continue;
                    }

                    var handRateMag = Math.Sqrt((gx[0] * gx[0]) + (gy[0] * gy[0]) + (gz[0] * gz[0]));
                    var fingerRateMag = Math.Sqrt(
                        (gx[i + 1] * gx[i + 1]) + (gy[i + 1] * gy[i + 1]) + (gz[i + 1] * gz[i + 1]));

                    // 加速度重力方向（单位向量）；同时计算幅值是否贴近 1g
                    var accNearG = false;
                    var aHand = default(System.Windows.Media.Media3D.Vector3D);
                    var aFingerInHand = default(System.Windows.Media.Media3D.Vector3D);
                    if (hasAcc[0] && hasAcc[i + 1])
                    {
                        var ah = new System.Windows.Media.Media3D.Vector3D(ax[0], ay[0], az[0]);
                        var af = new System.Windows.Media.Media3D.Vector3D(ax[i + 1], ay[i + 1], az[i + 1]);
                        var mh = ah.Length;
                        var mf = af.Length;
                        accNearG = mh > 0.80 && mh < 1.20 && mf > 0.80 && mf < 1.20;
                        if (mh > 1e-6 && mf > 1e-6)
                        {
                            ah /= mh;
                            af /= mf;
                            aHand = ah;
                            aFingerInHand = RotateVector(cfg.Mount, af);
                        }
                    }

                    var tiltRaw = 0.0;
                    var tiltOk = accNearG
                                 && TryComputeTiltRawDeg(aHand, aFingerInHand, cfg.BendAxisHand, out tiltRaw);
                    var tiltDeg = tiltOk
                        ? NormalizeDeg(tiltRaw - cfg.TiltZeroDeg)
                        : double.NaN;

                    var splayTiltOk = false;
                    var splayTiltDeg = double.NaN;
                    if (accNearG && cfg.HasSplay
                        && TryComputeTiltRawDeg(aHand, aFingerInHand, cfg.SplayAxisHand, out var splayTiltRaw))
                    {
                        splayTiltOk = true;
                        splayTiltDeg = NormalizeDeg(splayTiltRaw - cfg.SplayTiltZeroDeg);
                    }

                    var canIntegrate = _imuGyroAngleValid[i] && havePrev && dtMs > 0 && dtMs <= 250;
                    if (!canIntegrate)
                    {
                        // 首次/断流恢复：用重力倾斜直接给出绝对弯曲角，否则从 0 开始
                        _imuBendDeg[i] = tiltOk ? tiltDeg : 0.0;
                        _imuSplayDeg[i] = splayTiltOk ? splayTiltDeg : 0.0;
                        _imuTiltDeg[i] = tiltOk ? tiltDeg : 0.0;
                        _imuSplayTiltDeg[i] = splayTiltOk ? splayTiltDeg : 0.0;
                        _imuGyroAngleValid[i] = true;
                        continue;
                    }

                    var dtSec = Math.Clamp(dtMs * 0.001, 0.0, 0.25);
                    const double radToDeg = 180.0 / Math.PI;
                    var nH = cfg.BendAxisHand;
                    var nF = cfg.BendAxisFinger;

                    // 标量轴投影差分：
                    //   θdot = ω_f·(R_mᵀn) - ω_h·n
                    // 手指弯曲绕关节轴时 n 在手指机体系里也是固定轴，所以该式对任意弯曲角、
                    // 任意手掌整体转动都精确成立，不需要相对姿态四元数。
                    var curBendRate =
                        ((gx[i + 1] * nF.X) + (gy[i + 1] * nF.Y) + (gz[i + 1] * nF.Z))
                        - ((gx[0] * nH.X) + (gy[0] * nH.Y) + (gz[0] * nH.Z));
                    var prevBendRate = curBendRate;
                    if (_imuGyroPrevValid[0] && _imuGyroPrevValid[i + 1])
                    {
                        prevBendRate =
                            ((_imuGyroPrevGx[i + 1] * nF.X) + (_imuGyroPrevGy[i + 1] * nF.Y) + (_imuGyroPrevGz[i + 1] * nF.Z))
                            - ((_imuGyroPrevGx[0] * nH.X) + (_imuGyroPrevGy[0] * nH.Y) + (_imuGyroPrevGz[0] * nH.Z));
                    }

                    var bend = _imuBendDeg[i] + 0.5 * (prevBendRate + curBendRate) * dtSec * radToDeg;

                    var splay = _imuSplayDeg[i];
                    if (cfg.HasSplay)
                    {
                        var mH = cfg.SplayAxisHand;
                        var mF = cfg.SplayAxisFinger;
                        var curSplayRate =
                            ((gx[i + 1] * mF.X) + (gy[i + 1] * mF.Y) + (gz[i + 1] * mF.Z))
                            - ((gx[0] * mH.X) + (gy[0] * mH.Y) + (gz[0] * mH.Z));
                        var prevSplayRate = curSplayRate;
                        if (_imuGyroPrevValid[0] && _imuGyroPrevValid[i + 1])
                        {
                            prevSplayRate =
                                ((_imuGyroPrevGx[i + 1] * mF.X) + (_imuGyroPrevGy[i + 1] * mF.Y) + (_imuGyroPrevGz[i + 1] * mF.Z))
                                - ((_imuGyroPrevGx[0] * mH.X) + (_imuGyroPrevGy[0] * mH.Y) + (_imuGyroPrevGz[0] * mH.Z));
                        }

                        splay += 0.5 * (prevSplayRate + curSplayRate) * dtSec * radToDeg;
                    }

                    // 静止/慢速且加速度贴近 1g 时，用重力倾斜做慢速绝对校正吸收陀螺零偏漂移。
                    // 快速运动/有线性加速度时只信任陀螺，不会把运动加速度误当倾斜。
                    var quiet = accNearG && handRateMag < 0.6 && fingerRateMag < 0.6;
                    if (tiltOk)
                    {
                        _imuTiltDeg[i] = tiltDeg;
                        if (quiet)
                        {
                            var diff = NormalizeDeg(tiltDeg - bend);
                            if (Math.Abs(diff) < 60.0)
                            {
                                var k = 1.0 - Math.Exp(-dtSec / 0.8);
                                bend += diff * k;
                            }
                        }
                    }

                    if (splayTiltOk)
                    {
                        _imuSplayTiltDeg[i] = splayTiltDeg;
                        if (quiet)
                        {
                            var diff = NormalizeDeg(splayTiltDeg - splay);
                            if (Math.Abs(diff) < 60.0)
                            {
                                var k = 1.0 - Math.Exp(-dtSec / 1.5);
                                splay += diff * k;
                            }
                        }
                    }

                    _imuBendDeg[i] = Math.Clamp(bend, -90.0, 300.0);
                    _imuSplayDeg[i] = Math.Clamp(splay, -180.0, 180.0);
                }
            }

            // ── 旧 v9 兼容路径：陀螺差分四元数积分 ──
            for (var i = 0; i < 5; i++)
            {
                if (!hasQ[0] || !hasQ[i + 1])
                {
                    continue;
                }

                if (!_imuRelGyroValid[i])
                {
                    continue;   // 等 UI 线程用绝对姿态初始化
                }

                if (!havePrev || !_imuGyroPrevFrameValid)
                {
                    continue;
                }

                System.Windows.Media.Media3D.Quaternion rel;
                var gyroUsable = hasGyro[0] && hasGyro[i + 1] && dtMs <= 120;
                if (gyroUsable)
                {
                    // 梯形积分：用上一帧与当前帧角速度的平均值
                    var px = _imuGyroPrevValid[0] ? _imuGyroPrevGx[0] : gx[0];
                    var py = _imuGyroPrevValid[0] ? _imuGyroPrevGy[0] : gy[0];
                    var pz = _imuGyroPrevValid[0] ? _imuGyroPrevGz[0] : gz[0];
                    var fx = _imuGyroPrevValid[i + 1] ? _imuGyroPrevGx[i + 1] : gx[i + 1];
                    var fy = _imuGyroPrevValid[i + 1] ? _imuGyroPrevGy[i + 1] : gy[i + 1];
                    var fz = _imuGyroPrevValid[i + 1] ? _imuGyroPrevGz[i + 1] : gz[i + 1];

                    var dh = QuatFromRotationVector(
                        (px + gx[0]) * 0.5 * dt,
                        (py + gy[0]) * 0.5 * dt,
                        (pz + gz[0]) * 0.5 * dt);
                    var df = QuatFromRotationVector(
                        (fx + gx[i + 1]) * 0.5 * dt,
                        (fy + gy[i + 1]) * 0.5 * dt,
                        (fz + gz[i + 1]) * 0.5 * dt);

                    rel = MultiplyQuat(
                        MultiplyQuat(ConjugateQuat(dh), _imuRelGyro[i]),
                        df);
                }
                else if (_imuGyroPrevQuatValid[0] && _imuGyroPrevQuatValid[i + 1] && dtMs <= 500)
                {
                    // 丢包/无角速度兜底：用四元数本体增量桥接
                    var dh = MultiplyQuat(ConjugateQuat(_imuGyroPrevQuat[0]), q[0]);
                    var df = MultiplyQuat(ConjugateQuat(_imuGyroPrevQuat[i + 1]), q[i + 1]);
                    rel = MultiplyQuat(
                        MultiplyQuat(ConjugateQuat(dh), _imuRelGyro[i]),
                        df);
                }
                else
                {
                    continue;
                }

                _imuRelGyro[i] = NormalizeQuatOrDefault(rel, _imuRelGyro[i]);
            }

            _imuGyroPrevMillis = millis;
            _imuGyroPrevSeq = seq;
            _imuGyroPrevFrameValid = true;
            for (var ch = 0; ch < 6; ch++)
            {
                _imuGyroPrevQuat[ch] = q[ch];
                _imuGyroPrevQuatValid[ch] = hasQ[ch];
                _imuGyroPrevGx[ch] = gx[ch];
                _imuGyroPrevGy[ch] = gy[ch];
                _imuGyroPrevGz[ch] = gz[ch];
                _imuGyroPrevValid[ch] = hasGyro[ch];
            }
        }
    }

    /// <summary>USB 串口来的一行数据：只处理 OFADC 帧。</summary>
    private void OnUsbRuntimeLine(string portName, string line)
    {
        if (string.IsNullOrWhiteSpace(line)
            || !line.StartsWith("OFADC,", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!UdpRuntimeMonitor.TryParseAdcPacket(
                line, out var raws, out var mask, out var trackingEnabled,
                out var joystickRawX, out var joystickRawY, out var joystickPressed, out var buttonFlags))
        {
            return;
        }

        _lastUsbFrameUtc = DateTime.UtcNow;
        OnPacketReceived("usb:" + portName, raws, mask, trackingEnabled,
            joystickRawX, joystickRawY, joystickPressed, buttonFlags);
    }

    /// <summary>有 USB 在线设备时读串口数据；Wi-Fi 已经在供数据时不占用串口。</summary>
    private void SyncUsbRuntimeReader()
    {
        // 设备拔插后 COM 口可能变号：只用"当前确实存在"的串口
        var livePorts = System.IO.Ports.SerialPort.GetPortNames();
        var candidate = _vm.Devices
            .Where(item => !string.IsNullOrWhiteSpace(item.SerialPort))
            .OrderByDescending(item => item.UsbConnected)
            .Select(item => item.SerialPort)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(port => livePorts.Contains(port, StringComparer.OrdinalIgnoreCase));

        var currentPort = _usbRuntimeReader.CurrentPort;

        if (candidate is null)
        {
            // 记录里的串口已经不存在（比如拔掉了）：先关掉，等新口出现
            if (!string.IsNullOrWhiteSpace(currentPort) && !livePorts.Contains(currentPort, StringComparer.OrdinalIgnoreCase))
            {
                _usbRuntimeReader.Stop();
            }

            return;
        }

        if (DateTime.UtcNow < _usbReaderResumeAfterUtc)
        {
            return;
        }

        // 刷写/写配置全过程都要独占串口：这段时间任何 UI 刷新都不能把它抢回去，
        // 否则 espflash 打开端口会失败（os error 3），表现为"第一次刷写总是失败"。
        if (_firmwareBusy)
        {
            _usbRuntimeReader.Stop();
            return;
        }

        // Wi-Fi 已经在供数据：立刻让出串口
        if ((DateTime.UtcNow - _lastUdpFrameUtc).TotalSeconds < 2)
        {
            _usbRuntimeReader.Stop();
            return;
        }

        // 看门狗：端口开着但 3 秒没有任何 USB 帧 → 关掉重开（换口/掉线自愈）
        if (!string.IsNullOrWhiteSpace(currentPort)
            && _lastUsbFrameUtc != DateTime.MinValue
            && (DateTime.UtcNow - _lastUsbFrameUtc).TotalSeconds > 3)
        {
            _usbRuntimeReader.Stop();
            _usbReaderResumeAfterUtc = DateTime.UtcNow.AddSeconds(1);
            return;
        }

        if (!string.Equals(currentPort, candidate, StringComparison.OrdinalIgnoreCase))
        {
            _usbRuntimeReader.Start(candidate);
        }
    }

    private void OnHeartbeatReceived(string sourceIp, SerialStatusDto status)
    {
        var nowUtc = DateTime.UtcNow;
        if (status.ChipTempC > 0)
        {
            _lastChipTempOverall = status.ChipTempC;
            _lastChipTempUtc = nowUtc;
        }

        _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            CacheHeartbeat(sourceIp, status, nowUtc);
            UpdateKnownDeviceFromHeartbeat(sourceIp, status);
            _udpSeenByIp[sourceIp] = nowUtc;
            RequestDashboardRefresh(nowUtc, forceRefresh: true);
        }));
    }

    // 本次会话最近一次配网用过密码：刷写会清空设备 Wi-Fi 配置，刷完用它自动重新配网。
    // 只存在内存里，不落盘。
    private string _lastWifiPassword = string.Empty;

    // 最后已知的芯片温度（按设备 Id），避免某次快照没带温度时界面闪成 "--"
    private readonly Dictionary<string, int> _lastChipTempById = new(StringComparer.OrdinalIgnoreCase);

    // 本次 GUI 会话里连过的设备（用来区分"从没连过"和"连过又断开"）
    private readonly HashSet<string> _sessionConnectedDeviceKeys = new(StringComparer.OrdinalIgnoreCase);

    // USB 串口实时数据（设备没连 Wi-Fi 时用）
    private readonly OpenFinger.Control.Core.UsbRuntimeReader _usbRuntimeReader = new();
    private DateTime _lastUsbFrameUtc = DateTime.MinValue;
    private DateTime _usbReaderResumeAfterUtc = DateTime.MinValue;
    private DateTime _lastUdpFrameUtc = DateTime.MinValue;
    // 全局最后一次温度（任何路径收到都记录），用于兜底：Wi-Fi 在线但某条快照路径没带温度
    private int _lastChipTempOverall = int.MinValue;
    private DateTime _lastChipTempUtc = DateTime.MinValue;

    /// <summary>临时让出串口给"写配置"这类一次性串口命令用，避免端口被 USB 读取器占着。</summary>
    private void PauseUsbRuntimeReader(TimeSpan holdOff)
    {
        _usbRuntimeReader.Stop();
        _usbReaderResumeAfterUtc = DateTime.UtcNow + holdOff;
    }

    private async Task SendProvisionAsync(string wifiPassword)
    {
        if (!string.IsNullOrWhiteSpace(wifiPassword))
        {
            _lastWifiPassword = wifiPassword;
        }
        if (_vm.SelectedDevice is null)
        {
            SetPinnedStatusLine("先选择设备。");
            return;
        }

        if (string.IsNullOrWhiteSpace(_vm.Ssid))
        {
            SetPinnedStatusLine("Wi-Fi 名称不能为空。");
            return;
        }

        var configuredHostIp = string.IsNullOrWhiteSpace(_vm.HostIp) ? "auto" : _vm.HostIp.Trim();
        var hostIp = OpenFingerWire.ResolveHostIp(configuredHostIp, _vm.SelectedDevice.StaIp);
        if (string.IsNullOrWhiteSpace(hostIp)
            || string.Equals(hostIp, "auto", StringComparison.OrdinalIgnoreCase))
        {
            SetPinnedStatusLine("没有解析出本机局域网 IP。请在“主机 IP”里手填电脑的局域网地址（固件不接受 auto）。");
            return;
        }

        var udpPort = int.TryParse(_vm.UdpPort, out var parsedUdp) ? parsedUdp : 39001;
        var adcMask = int.TryParse(_vm.AdcMask, out var parsedMask) ? parsedMask : 31;
        // 写配置走串口命令：先放开端口，避免与 USB 数据读取冲突（否则报"被拒绝"）
        PauseUsbRuntimeReader(TimeSpan.FromSeconds(6));

        var command = OpenFingerWire.BuildProvisionCommand(_vm.Ssid, wifiPassword, hostIp, udpPort, adcMask, _vm.Role);
        // 记录到本机历史，下次配网可直接从下拉框选，不必再输密码。
        Core.WifiHistoryStore.Remember(_vm.Ssid, wifiPassword);
        var transportLabel = GetSelectedCommandTransportLabel();

        if (IsSelectedUsbUsable())
        {
            PauseUsbRuntimeReader(TimeSpan.FromSeconds(6));   // 让出串口
            await OpenFingerWire.SendSerialCommandAsync(_vm.SelectedDevice.SerialPort, command);
        }
        else
        {
            SetPinnedStatusLine("当前设备没有可用的 USB 写入通道。请先连接 USB。");
            return;
        }

        SaveKnownDevice(_vm.SelectedDevice, configuredHostIp, udpPort, adcMask, _vm.Role);
        AppendLog($"已通过 {transportLabel} 发送配网命令: {command}");
        SetPinnedStatusLine($"已通过 {transportLabel} 发送配网命令，正在等待设备确认...");

        var ack = await WaitForSelectedDeviceStatusAsync(status =>
            string.Equals(status.State, "connecting", StringComparison.OrdinalIgnoreCase)
            || string.Equals(status.State, "connected", StringComparison.OrdinalIgnoreCase)
            || string.Equals(status.State, "connected_streaming", StringComparison.OrdinalIgnoreCase)
            || string.Equals(status.State, "streaming", StringComparison.OrdinalIgnoreCase)
            || string.Equals(status.State, "error", StringComparison.OrdinalIgnoreCase), TimeSpan.FromSeconds(6));

        if (ack is null)
        {
            SetPinnedStatusLine("已发送配置，但设备没有回状态。请检查 USB 串口是否稳定。");
            return;
        }

        if (string.Equals(ack.State, "error", StringComparison.OrdinalIgnoreCase))
        {
            SetPinnedStatusLine($"设备返回错误: {DescribeDeviceStatus(ack)}");
            return;
        }

        if (string.Equals(ack.State, "connecting", StringComparison.OrdinalIgnoreCase))
        {
            SetPinnedStatusLine($"设备已开始连接 Wi-Fi: {DescribeDeviceStatus(ack)}");
            var final = await WaitForSelectedDeviceStatusAsync(status =>
                string.Equals(status.State, "connected", StringComparison.OrdinalIgnoreCase)
                || string.Equals(status.State, "connected_streaming", StringComparison.OrdinalIgnoreCase)
                || string.Equals(status.State, "streaming", StringComparison.OrdinalIgnoreCase)
                || string.Equals(status.State, "error", StringComparison.OrdinalIgnoreCase), TimeSpan.FromSeconds(30));

            SetPinnedStatusLine(final is null
                ? "设备已开始连接 Wi-Fi，但 30 秒内没有确认结果。"
                : string.Equals(final.State, "error", StringComparison.OrdinalIgnoreCase)
                    ? $"Wi-Fi 连接失败: {DescribeDeviceStatus(final)}"
                    : $"Wi-Fi 连接成功: {DescribeDeviceStatus(final)}");
            return;
        }

        // 只报"已接受配置"会误导：设备可能已联网但并没有向本机推流（host_ip / 端口不对、
        // 或路由器隔离），这种状态下界面仍然收不到任何手指数据。这里把推流状态说清楚。
        SetPinnedStatusLine(ack.AdcStreaming == true
            ? $"Wi-Fi 已连接并开始推流: {DescribeDeviceStatus(ack)}"
            : $"设备已接受配置，但尚未推流（已联网却收不到数据流，请检查主机 IP / UDP 端口 / 网络隔离）: {DescribeDeviceStatus(ack)}");
    }

    private async Task SendRoleAsync()
    {
        if (_vm.SelectedDevice is null)
        {
            SetPinnedStatusLine("先选择设备。");
            return;
        }

        var command = OpenFingerWire.BuildRoleCommand(_vm.Role);
        var transportLabel = GetSelectedCommandTransportLabel();
        if (IsSelectedUsbUsable())
        {
            PauseUsbRuntimeReader(TimeSpan.FromSeconds(6));   // 让出串口
            await OpenFingerWire.SendSerialCommandAsync(_vm.SelectedDevice.SerialPort, command);
        }
        else
        {
            SetPinnedStatusLine("当前设备没有可用的 USB 写入通道。请先连接 USB。");
            return;
        }

        SaveKnownDevice(_vm.SelectedDevice, _config.Runtime.HostIp, _vm.SelectedDevice.UdpPort, _vm.SelectedDevice.AdcMask, _vm.Role);
        AppendLog($"已通过 {transportLabel} 发送角色命令: {_vm.Role}");
        SetPinnedStatusLine($"已通过 {transportLabel} 发送左右手设置，正在等待设备确认...");
        var status = await WaitForSelectedDeviceStatusAsync(item =>
            string.Equals(item.State, "configured", StringComparison.OrdinalIgnoreCase)
            || string.Equals(item.State, "streaming", StringComparison.OrdinalIgnoreCase)
            || string.Equals(item.State, "connected", StringComparison.OrdinalIgnoreCase)
            || string.Equals(item.State, "connected_streaming", StringComparison.OrdinalIgnoreCase)
            || string.Equals(item.State, "error", StringComparison.OrdinalIgnoreCase), TimeSpan.FromSeconds(5));
        SetPinnedStatusLine(status is null
            ? "已发送左右手设置，但没有收到确认。"
            : string.Equals(status.State, "error", StringComparison.OrdinalIgnoreCase)
                ? $"左右手设置失败: {DescribeDeviceStatus(status)}"
                : $"左右手已更新: {DescribeDeviceStatus(status)}");
    }

    private async Task SendIdentifyAsync()
    {
        if (_vm.SelectedDevice is null)
        {
            SetPinnedStatusLine("先选择设备。");
            return;
        }

        var transportLabel = GetSelectedCommandTransportLabel();
        if (IsSelectedUsbUsable())
        {
            PauseUsbRuntimeReader(TimeSpan.FromSeconds(6));   // 让出串口
            await OpenFingerWire.SendSerialCommandAsync(_vm.SelectedDevice.SerialPort, "OFIDENT");
        }
        else
        {
            SetPinnedStatusLine("当前设备没有可用的 USB 识别通道。请先连接 USB。");
            return;
        }

        AppendLog($"已通过 {transportLabel} 发送识别命令。");
        SetPinnedStatusLine($"已通过 {transportLabel} 发送识别命令，正在等待设备确认...");
        var status = await WaitForSelectedDeviceStatusAsync(item =>
            string.Equals(item.State, "identify", StringComparison.OrdinalIgnoreCase)
            || string.Equals(item.State, "error", StringComparison.OrdinalIgnoreCase), TimeSpan.FromSeconds(4));
        SetPinnedStatusLine(status is null
            ? "已发送识别命令，但设备没有确认。"
            : string.Equals(status.State, "error", StringComparison.OrdinalIgnoreCase)
                ? $"识别失败: {DescribeDeviceStatus(status)}"
                : $"识别灯已触发: {DescribeDeviceStatus(status)}");
    }

    private async Task<SerialStatusDto?> QuerySelectedDeviceStatusAsync()
    {        if (_vm.SelectedDevice is null || string.IsNullOrWhiteSpace(_vm.SelectedDevice.SerialPort))
        {
            return null;
        }

        try
        {
            var status = await OpenFingerWire.QuerySerialStatusAsync(_vm.SelectedDevice.SerialPort);
            if (status is not null)
            {
                CacheSerialStatus(_vm.SelectedDevice.SerialPort, status, DateTime.UtcNow);
                UpdateKnownDeviceFromStatus(_vm.SelectedDevice, status);
                return status;
            }
        }
        catch (Exception ex)
        {
            AppendLog($"USB 状态查询失败: {ex.Message}");
        }

        return null;
    }

    private async Task<SerialStatusDto?> WaitForSelectedDeviceStatusAsync(Func<SerialStatusDto, bool> predicate, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        SerialStatusDto? last = null;
        while (DateTime.UtcNow < deadline)
        {
            last = await QuerySelectedDeviceStatusAsync();
            if (last is not null)
            {
                AppendLog($"设备状态: {last.State ?? "-"} | {last.Message ?? "-"}");
                if (predicate(last))
                {
                    return last;
                }
            }

            await Task.Delay(600);
        }

        return last;
    }

    private async Task WaitForDeviceAfterFlashAsync()
    {
        _vm.StatusLine = "刷写完成，等待设备重启并重新识别...";

        // 刷写刚结束要反复占用串口，先让 USB 数据读取器别抢（20 秒足够走完重启+配置）
        PauseUsbRuntimeReader(TimeSpan.FromSeconds(20));

        // 刷写会清空设备保存的 Wi-Fi 配置；如果本次会话配过网，自动补发一次。
        if (!string.IsNullOrWhiteSpace(_lastWifiPassword))
        {
            try
            {
                await SendProvisionAsync(_lastWifiPassword);
                }
            catch (Exception ex)
            {
                AppendFriendlyFirmwareLine($"自动重新配网失败: {ex.Message}");
            }
        }
        var initialPort = _vm.FirmwarePort;
        var readyPort = await WaitForFirmwarePortReadyAsync(initialPort, FirmwarePortReadyTimeout);
        if (!string.Equals(initialPort, readyPort, StringComparison.OrdinalIgnoreCase))
        {
            AppendFriendlyFirmwareLine($"设备重启后串口已切换到 {readyPort}。");
        }

        _vm.FirmwarePort = readyPort;
    }

    private async Task ApplyRuntimeFirmwareConfigAsync(FirmwareConfig firmwareConfig)
    {
        if (string.IsNullOrWhiteSpace(_vm.FirmwarePort))
        {
            throw new InvalidOperationException("没有可用的设备串口，无法写入运行配置。");
        }

        var hostIp = OpenFingerWire.ResolveHostIp(_config.Runtime.HostIp, _vm.SelectedDevice?.StaIp);
        if (string.IsNullOrWhiteSpace(hostIp)
            || string.Equals(hostIp, "auto", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "没有解析出本机局域网 IP，无法写入运行配置。请在设置里手填电脑的局域网地址（固件不接受 auto）。");
        }

        var command = OpenFingerWire.BuildRuntimeConfigCommand(
            firmwareConfig,
            string.IsNullOrWhiteSpace(_vm.Role) ? _vm.SelectedDevice?.Role : _vm.Role,
            hostIp,
            int.TryParse(_vm.UdpPort, out var udpPort) ? udpPort : _config.Runtime.DeviceUdpPort);

        AppendFriendlyFirmwareLine("正在应用回报率、手型和 GPIO 预设...");

        // 发送前会探测一次设备状态，但"设备不回 OFSTATUS"绝不能成为不写配置的理由：
        // 命令是单向的（PC -> 设备），探测失败时直接用当前端口照发。
        var readyPort = _vm.FirmwarePort;
        try
        {
            readyPort = await WaitForFirmwarePortReadyAsync(_vm.FirmwarePort, TimeSpan.FromSeconds(10));
        }
        catch (Exception ex)
        {
            AppendFriendlyFirmwareLine($"设备未回应答，仍按当前端口写入配置: {ex.Message}");
            if (string.IsNullOrWhiteSpace(readyPort))
            {
                throw;
            }
        }

        await SendRuntimeConfigWithRetryAsync(readyPort, command);
        _vm.FirmwarePort = readyPort;
        await Task.Delay(500);
        AppendFriendlyFirmwareLine("运行配置已发送，开始回读确认。");
    }

    /// <summary>
    /// 内置 IMU 包自带推荐接线（manifest 的 default_profile.imu_sda / imu_scl / imu_hz）。
    /// 本地还完全没配过（6 个槽位全是 -1）时，用它预填 slot0（手背），
    /// 这样"内置固件包"开箱就是一套可直接用的默认接线。
    /// </summary>
    private void SeedImuPinsFromPackage(FirmwarePackageVm package)
    {
        try
        {
            var manifest = FirmwareCatalogService.LoadManifestOrThrow(package.ManifestPath);
            var profile = manifest.DefaultProfile;
            if (profile is null || profile.ImuSdaPin < 0 || profile.ImuSclPin < 0)
            {
                return;
            }

            static bool AllUnset(string text) => text
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .All(part => !int.TryParse(part.Trim(), out var value) || value < 0);

            if (!AllUnset(_vm.FirmwareImuSdaList) || !AllUnset(_vm.FirmwareImuSclList))
            {
                return;
            }

            _vm.FirmwareImuSdaList = $"{profile.ImuSdaPin},-1,-1,-1,-1,-1";
            _vm.FirmwareImuSclList = $"{profile.ImuSclPin},-1,-1,-1,-1,-1";
            if (profile.ImuHz is 50 or 100 or 200)
            {
                _vm.FirmwareImuHz = profile.ImuHz;
            }

            AppendFriendlyFirmwareLine(
                $"按内置固件包预填 IMU 引脚：SDA={profile.ImuSdaPin} SCL={profile.ImuSclPin}（其余位置未启用）。");
        }
        catch
        {
            // 预填失败不影响刷写，对话框会用现有配置。
        }
    }

    /// <summary>IMU 固件刷完后，把 SDA/SCL/频率/轴向映射单独下发（OFADC_CFG 已支持这些参数）。</summary>
    private async Task ApplyImuConfigAfterFlashAsync()
    {
        var port = _vm.FirmwarePort;
        if (string.IsNullOrWhiteSpace(port))
        {
            AppendFriendlyFirmwareLine("没有可用的串口，IMU 配置未下发。");
            return;
        }

        // imu_map 传 6 颗各自的映射（"a|b|c|d|e|f"）；固件也接受单份 "x,y,z" 表示 6 颗统一。
        var imuMapPayload = string.IsNullOrWhiteSpace(_vm.FirmwareImuMapList)
            ? _vm.FirmwareImuMap
            : _vm.FirmwareImuMapList;

        // 注意：这里只下发 imu_hz。纯 IMU 固件的 verify 已经把 imu_hz 当作 report_hz 上报
        // （见 esp32c3-openfinger.ino 的 OFSTATUS 构造），所以不用再额外发 report_hz——
        // 那样会顺手改掉 adcFps，对 POT 固件的 ADC 调度产生副作用。
        var command =
            $"OFADC_CFG imu_sda={_vm.FirmwareImuSdaList}&imu_scl={_vm.FirmwareImuSclList}" +
            $"&imu_hz={_vm.FirmwareImuHz}&imu_map={imuMapPayload}";

        try
        {
            SetFirmwareBusy(true, "正在写入 IMU 配置...");
            PauseUsbRuntimeReader(TimeSpan.FromSeconds(6));   // 让出串口
            await OpenFingerWire.SendSerialCommandAsync(port, command);
            AppendFriendlyFirmwareLine(
                $"IMU 配置已下发：SDA=[{_vm.FirmwareImuSdaList}] SCL=[{_vm.FirmwareImuSclList}] " +
                $"{_vm.FirmwareImuHz}Hz 映射=[{imuMapPayload}]");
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

    /// <summary>
    /// IMU 固件刷写后的配置是否需要跳过：只看 IMU 引脚/频率是否等于包内默认值。
    /// 之前这里错了——用 POT 的拇指/食指引脚去比较，IMU 刷写也会误判成"与默认一致"。
    /// </summary>
    private bool ShouldSkipPostFlashImuConfig(FirmwarePackageVm package)
    {
        try
        {
            var manifest = FirmwareCatalogService.LoadManifestOrThrow(package.ManifestPath);
            var profile = manifest.DefaultProfile;
            if (profile is null)
            {
                return false;
            }

            var current = ParseImuPinList(_vm.FirmwareImuSdaList);
            var currentScl = ParseImuPinList(_vm.FirmwareImuSclList);

            var sameSda = current.Count > 0 && current[0] == profile.ImuSdaPin;
            var sameScl = currentScl.Count > 0 && currentScl[0] == profile.ImuSclPin;
            var sameHz = profile.ImuHz <= 0 || profile.ImuHz == _vm.FirmwareImuHz;

            return sameSda && sameScl && sameHz;
        }
        catch
        {
            return false;
        }
    }

    private static List<int> ParseImuPinList(string? text)
    {
        var result = new List<int>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return result;
        }

        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (int.TryParse(part, out var value))
            {
                result.Add(value);
            }
        }

        return result;
    }

    /// <summary>设备当前回报率是否已经等于这次选择的值（不一致就必须写配置）。</summary>
    private bool DeviceMatchesSelectedReportRate(int selectedHz)
    {
        if (selectedHz <= 0)
        {
            return false;
        }

        var deviceHz = _vm.SelectedDevice?.ReportHz ?? 0;
        return deviceHz == selectedHz;
    }

    private static bool ShouldSkipPostFlashRuntimeConfig(FirmwarePackageVm package, FirmwareConfig firmwareConfig)
    {
        if (!string.Equals(FirmwareTargetCatalog.NormalizeTarget(firmwareConfig.Target), FirmwareTargetCatalog.Esp32S3, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            var manifest = FirmwareCatalogService.LoadManifestOrThrow(package.ManifestPath);
            var profile = manifest.DefaultProfile;
            if (profile is null)
            {
                return false;
            }

            return string.Equals(FirmwareTargetCatalog.NormalizeTarget(manifest.Target), FirmwareTargetCatalog.Esp32S3, StringComparison.OrdinalIgnoreCase)
                && (manifest.ReportRateHz <= 0 || manifest.ReportRateHz == firmwareConfig.ReportRateHz)
                && profile.ThumbPin == firmwareConfig.ThumbPin
                && profile.IndexPin == firmwareConfig.IndexPin
                && profile.MiddlePin == firmwareConfig.MiddlePin
                && profile.RingPin == firmwareConfig.RingPin
                && profile.PinkyPin == firmwareConfig.PinkyPin
                && profile.TrackingSwitchPin == firmwareConfig.TrackingSwitchPin
                && profile.JoystickVrxPin == firmwareConfig.JoystickVrxPin
                && profile.JoystickVryPin == firmwareConfig.JoystickVryPin
                && profile.JoystickSwPin == firmwareConfig.JoystickSwPin
                && string.Equals(profile.TrackingSwitchMode ?? "disabled", firmwareConfig.TrackingSwitchMode ?? "disabled", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private async Task<JsonObject> WaitForFirmwareVerificationAsync()
    {
        var deadline = DateTime.UtcNow.AddSeconds(18);
        string? lastMessage = null;
        string currentPort = _vm.FirmwarePort;

        while (DateTime.UtcNow < deadline)
        {
            currentPort = await WaitForFirmwarePortReadyAsync(currentPort, TimeSpan.FromSeconds(6));
            _vm.FirmwarePort = currentPort;

            JsonObject payload;
            try
            {
                payload = await FirmwareToolClient.RunJsonAsync("verify", "--port", currentPort);
            }
            catch (Exception ex) when (IsTransientFirmwareVerifyFailure(ex.Message))
            {
                lastMessage = ex.Message;
                await Task.Delay(900);
                continue;
            }

            if (payload["ok"]?.GetValue<bool>() == true)
            {
                return payload;
            }

            lastMessage = payload["message"]?.GetValue<string>() ?? "设备没有返回状态。";
            if (!IsTransientFirmwareVerifyFailure(lastMessage))
            {
                return payload;
            }

            await Task.Delay(900);
        }

        var fallbackMessage = lastMessage ?? "设备在规定时间内没有返回固件状态。";
        throw new InvalidOperationException(await ResolveFirmwareVerificationFailureMessageAsync(currentPort, fallbackMessage));
    }

    private async Task<string> ResolveFirmwareVerificationFailureMessageAsync(string port, string fallbackMessage)
    {
        var bootloaderMessage = await TryDiagnoseBootloaderModeAsync(port);
        return string.IsNullOrWhiteSpace(bootloaderMessage) ? fallbackMessage : bootloaderMessage;
    }

    private async Task<string?> TryDiagnoseBootloaderModeAsync(string port)
    {
        if (string.IsNullOrWhiteSpace(port))
        {
            return null;
        }

        try
        {
            var payload = await FirmwareToolClient.RunJsonAsync("bootloader-info", "--port", port);
            if (!(payload["ok"]?.GetValue<bool>() ?? false))
            {
                return null;
            }

            AppendFriendlyFirmwareLine($"诊断结果：{port} 当前仍能被芯片 ROM 下载器识别，应用没有真正启动。");
            return "固件已经刷入，但设备重启后仍停在芯片 ROM 下载模式，没有进入 OpenFinger 应用。对 ESP32-S3 原生 USB 板子，这既可能是 BOOT/GPIO0 被拉低，也可能是刷写后复位方式不对，芯片没有真正跳回应用。我已经改成更适合 USB Serial/JTAG 的复位方式；如果仍失败，再检查 BOOT 按键和 GPIO0 是否被意外拉低。";
        }
        catch
        {
            return null;
        }
    }

    private void UpdateProcessStatus()
    {
        _steamVrDriverSnapshot = ReadSteamVrDriverSnapshot();
        ApplyProcessStatusSnapshot(ReadProcessStatusSnapshot());
    }

    private static ProcessStatusSnapshot ReadProcessStatusSnapshot()
    {
        return new ProcessStatusSnapshot
        {
            SteamVrRunning = Process.GetProcessesByName("vrmonitor").Any(),
            VrServerRunning = Process.GetProcessesByName("vrserver").Any(),
            BridgeRunning = Process.GetProcessesByName("openfinger_controller_bridge").Any(),
            LegacyServiceRunning = Process.GetProcessesByName("openfinger_service").Any()
        };
    }

    private static void StopSteamVrProcesses()
    {
        foreach (var processName in new[] { "vrmonitor", "vrserver", "vrcompositor", "vrdashboard" })
        {
            foreach (var process in Process.GetProcessesByName(processName))
            {
                try
                {
                    process.Kill(true);
                    process.WaitForExit(3000);
                }
                catch
                {
                }
            }
        }
    }

    private void ApplyProcessStatusSnapshot(ProcessStatusSnapshot snapshot)
    {
        _vm.SteamVrStatus = snapshot.SteamVrRunning ? "SteamVR: 运行中" : "SteamVR: 未运行";
        _vm.VrServerStatus = snapshot.VrServerRunning ? "vrserver: 运行中" : "vrserver: 未运行";
        _vm.BridgeStatus = snapshot.BridgeRunning ? "bridge: 已启动" : "bridge: 未启动";
        _vm.ServiceStatus = snapshot.LegacyServiceRunning ? "service: 冲突中" : "service: 已停用";
    }

    private void ApplySelectedDeviceState()
    {
        if (_vm.SelectedDevice is null)
        {
            _lastFirmwareSelectionDeviceId = string.Empty;
            _vm.FirmwareDetectedTarget = "未识别";
            _vm.FirmwareDetectedVersion = "--";
            _vm.FirmwareDetectedReportRate = "--";
            SelectRecommendedFirmwarePackage();
            return;
        }

        _vm.Role = NormalizeRoleForUi(_vm.SelectedDevice.Role, _vm.Role);
        if (!string.Equals(_vm.SelectedDevice.Role, _vm.Role, StringComparison.OrdinalIgnoreCase))
        {
            _vm.SelectedDevice.Role = _vm.Role;
        }
        _vm.UdpPort = _vm.SelectedDevice.UdpPort.ToString();
        var resolvedTarget = ResolveFirmwareTargetForDevice(_vm.SelectedDevice);

        // 优先用最近一次 verify/刷写确认到的固件信息：
        // 设备对象里的 FirmwareVersion 在刷写后一段时间内还是旧值，
        // 直接用它会让界面从"刚刷进去的版本"跳回旧版本。
        //
        // 匹配条件放宽：设备刚重启时 SelectedDevice.SerialPort 可能还是空或旧值，
        // 只要"当前刷写串口"和验证时的串口一致就算同一台设备。
        var verifiedForThisDevice = !string.IsNullOrWhiteSpace(_verifiedFirmwareVersion)
            && (string.IsNullOrWhiteSpace(_verifiedFirmwarePort)
                || string.IsNullOrWhiteSpace(_vm.FirmwarePort)
                || string.Equals(_vm.FirmwarePort, _verifiedFirmwarePort, StringComparison.OrdinalIgnoreCase)
                || string.Equals(_vm.SelectedDevice.SerialPort, _verifiedFirmwarePort, StringComparison.OrdinalIgnoreCase));

        _vm.FirmwareDetectedTarget = verifiedForThisDevice && !string.IsNullOrWhiteSpace(_verifiedFirmwareTarget)
            ? FirmwareTargetCatalog.Get(_verifiedFirmwareTarget).Label
            : FirmwareTargetCatalog.Get(resolvedTarget).Label;

        _vm.FirmwareDetectedVersion = verifiedForThisDevice
            ? _verifiedFirmwareVersion
            : (string.IsNullOrWhiteSpace(_vm.SelectedDevice.FirmwareVersion) ? "--" : _vm.SelectedDevice.FirmwareVersion);

        _vm.FirmwareDetectedReportRate = verifiedForThisDevice && !string.IsNullOrWhiteSpace(_verifiedFirmwareReportHz)
            ? _verifiedFirmwareReportHz
            : (_vm.SelectedDevice.ReportHz > 0 ? $"{_vm.SelectedDevice.ReportHz} Hz" : "--");

        if (_suspendFirmwareSelectionSync)
        {
            return;
        }

        var currentDeviceId = _vm.SelectedDevice.Id ?? string.Empty;
        var isNewDeviceSelection = !string.Equals(_lastFirmwareSelectionDeviceId, currentDeviceId, StringComparison.OrdinalIgnoreCase);
        if (!isNewDeviceSelection)
        {
            return;
        }

        // 换设备了：清掉上一台设备的已验证固件缓存，避免串到新设备上。
        _verifiedFirmwarePort = string.Empty;
        _verifiedFirmwareVersion = string.Empty;
        _verifiedFirmwareTarget = string.Empty;
        _verifiedFirmwareReportHz = string.Empty;

        _lastFirmwareSelectionDeviceId = currentDeviceId;
        _firmwareReportRateUserOverride = false;
        if (!string.Equals(_vm.FirmwareTarget, resolvedTarget, StringComparison.OrdinalIgnoreCase))
        {
            _vm.FirmwareTarget = resolvedTarget;
            return;
        }

        SelectRecommendedFirmwarePackage();
        ApplyPackageSelectionDefaults(forcePackageDefaults: true, forceReportRate: true);
    }

    private void RefreshUiFromState()
    {
        // 顶部「当前控制器」按钮与共享配置保持一致
        StatusPageView.SetHandRoleMode(ClaimHandRole);
        UpdateCompactHandRoleButton();
        SyncUsbRuntimeReader();
        var leftDevice = ResolveDeviceForSide("left");
        var rightDevice = ResolveDeviceForSide("right");
        var homeState = BuildHomeDashboardState(leftDevice, rightDevice);
        var allowVisiblePageUpdates = !(_isHiddenToTray && _config.Ui.Tray.ReduceLoadWhenHidden);
        UpdateChromeStatus(homeState, leftDevice, rightDevice);

        if (allowVisiblePageUpdates && HomePageView.Visibility == Visibility.Visible)
        {
            HomePageView.UpdateDashboard(homeState);
        }

        if (allowVisiblePageUpdates && FirmwarePageView.Visibility == Visibility.Visible)
        {
            FirmwarePageView.UpdateDashboard(BuildFirmwareDashboardState());
        }

        // 引脚配置卡片随目标固件切换：IMU 显示 6 颗 SDA/SCL/轴向，POT 显示手指/开关/外设。
        SyncFirmwarePinConfigPanels();

        if (allowVisiblePageUpdates && CalibrationPageView.Visibility == Visibility.Visible)
        {
            CalibrationPageView.RefreshFingerCards(_vm.LeftFingers, _vm.RightFingers, _vm.LeftJoystick, _vm.RightJoystick);
        }

        if (allowVisiblePageUpdates && GesturePageView.Visibility == Visibility.Visible)
        {
            GesturePageView.UpdateDashboard(BuildGestureDashboardState());
        }

        if (allowVisiblePageUpdates && StatusPageView.Visibility == Visibility.Visible)
        {
            StatusPageView.UpdateStatus(BuildDiagnosticsDashboardState(leftDevice, rightDevice));
        }

        if (allowVisiblePageUpdates && LogPageView.Visibility == Visibility.Visible)
        {
            var diagnostics = BuildDiagnosticsDashboardState(leftDevice, rightDevice);
            LogPageView.UpdateLogs(diagnostics.FriendlyLog, diagnostics.RawLog);
        }

        if (allowVisiblePageUpdates && SettingsPageView.Visibility == Visibility.Visible)
        {
            SettingsPageView.UpdateSettings(BuildSettingsDashboardState());
        }
    }

    private string BuildPendingFirmwareSummary()
    {
        var package = ResolveSelectedFirmwarePackage();
        if (package is not null)
        {
            return $"{package.DisplayName} · {package.Version} · {_vm.FirmwareReportRateHz} Hz";
        }

        var label = FirmwareTargetCatalog.Get(_vm.FirmwareTarget).Label;
        return $"{label} · {_vm.FirmwareReportRateHz} Hz";
    }

    /// <summary>把固件版本显示成 POT_x.y.z / IMU_x.y.z。</summary>
    internal static string FormatFirmwareVersion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "-";
        }

        var value = raw.Trim();

        if (value.Contains("imu", StringComparison.OrdinalIgnoreCase))
        {
            var number = value.Replace("-imu", string.Empty, StringComparison.OrdinalIgnoreCase)
                              .Replace("imu", string.Empty, StringComparison.OrdinalIgnoreCase)
                              .Replace("_", string.Empty)
                              .Trim();
            return string.IsNullOrWhiteSpace(number) ? "IMU" : $"IMU_{number}";
        }

        var potNumber = value.Replace("-pot", string.Empty, StringComparison.OrdinalIgnoreCase)
                             .Replace("pot", string.Empty, StringComparison.OrdinalIgnoreCase)
                             .Replace("_", string.Empty)
                             .Trim();
        return string.IsNullOrWhiteSpace(potNumber) ? "POT" : $"POT_{potNumber}";
    }

    private string BuildDetectedFirmwareSummary()
    {
        if (_vm.SelectedDevice is null
            && string.IsNullOrWhiteSpace(_vm.FirmwareDetectedTarget)
            && string.IsNullOrWhiteSpace(_vm.FirmwareDetectedVersion))
        {
            return "未选择设备";
        }

        return $"{_vm.FirmwareDetectedTarget} · {FormatFirmwareVersion(_vm.FirmwareDetectedVersion)} · {_vm.FirmwareDetectedReportRate}";
    }

    private HomeDashboardState BuildHomeDashboardState(DeviceVm? leftDevice, DeviceVm? rightDevice)
    {
        var left = BuildDeviceReadinessState("左手", leftDevice);
        var right = BuildDeviceReadinessState("右手", rightDevice);
        var connectedDevices = _vm.Devices.Where(IsDeviceConnected).ToList();
        var readyDevices = new[] { leftDevice, rightDevice }.Count(IsDeviceReadyForUse);
        var overall = readyDevices > 0
            ? new StatusBadge(readyDevices >= 2 ? "系统可直接使用" : "已准备好一只手", UiTone.Success)
            : connectedDevices.Count > 0
                ? new StatusBadge("设备已连接，仍需完成设置", UiTone.Info)
                : new StatusBadge("等待连接第一只设备", UiTone.Neutral);

        var nextActionTitle = "连接第一只设备";
        var nextActionDescription = "前往设备页搜索硬件，确认左手/右手归属后继续。";
        var primaryActionKey = "devices";
        var primaryActionLabel = "连接设备";
        var secondaryActionKey = "diagnostics";
        var secondaryActionLabel = "打开诊断";

        if (connectedDevices.Count > 0 && connectedDevices.Any(device => string.IsNullOrWhiteSpace(device.FirmwareVersion)))
        {
            nextActionTitle = "检查并刷写固件";
            nextActionDescription = "设备已经接入，但还没有可靠的固件信息。建议先完成固件刷写。";
            primaryActionKey = "firmware";
            primaryActionLabel = "打开固件刷写";
            secondaryActionKey = "devices";
            secondaryActionLabel = "返回设备页";
        }
        else if (connectedDevices.Count > 0 && connectedDevices.Any(device => !IsCalibrationStateReady(device.CalibrationState)))
        {
            nextActionTitle = "完成校准";
            nextActionDescription = "固件和连接已基本就绪，下一步请记录张开值与握拳值。";
            primaryActionKey = "calibration";
            primaryActionLabel = "开始校准";
            secondaryActionKey = "firmware";
            secondaryActionLabel = "查看固件";
        }
        else if (readyDevices > 0 && !IsSteamVrDriverReady(_steamVrDriverSnapshot))
        {
            nextActionTitle = _steamVrDriverSnapshot.Registered ? "更新 SteamVR 驱动" : "安装 SteamVR 驱动";
            nextActionDescription = _steamVrDriverSnapshot.Registered
                ? "检测到当前 SteamVR 驱动不是这次发行版自带的版本，建议先更新驱动再进入使用环境。"
                : "当前还没有把 OpenFinger 驱动注册到 SteamVR，先安装驱动再继续。";
            primaryActionKey = "driver";
            primaryActionLabel = _steamVrDriverSnapshot.Registered ? "更新驱动" : "安装驱动";
            secondaryActionKey = "diagnostics";
            secondaryActionLabel = "查看诊断";
        }
        else if (readyDevices > 0 && !TrimStatusPrefix(_vm.SteamVrStatus).Contains("运行中", StringComparison.OrdinalIgnoreCase))
        {
            nextActionTitle = "启动 SteamVR";
            nextActionDescription = "硬件侧已经准备完成，打开使用环境后即可进入日常使用状态。";
            primaryActionKey = "steamvr";
            primaryActionLabel = "启动 SteamVR";
            secondaryActionKey = "diagnostics";
            secondaryActionLabel = "查看环境";
        }
        else if (readyDevices > 0)
        {
            nextActionTitle = "系统可直接使用";
            nextActionDescription = "设备、固件、校准和运行环境都已达到可用状态。";
            primaryActionKey = "calibration";
            primaryActionLabel = "查看校准";
            secondaryActionKey = "devices";
            secondaryActionLabel = "管理设备";
        }

        return new HomeDashboardState
        {
            Overall = overall,
            NextActionTitle = nextActionTitle,
            NextActionDescription = nextActionDescription,
            PrimaryActionKey = primaryActionKey,
            PrimaryActionLabel = primaryActionLabel,
            SecondaryActionKey = secondaryActionKey,
            SecondaryActionLabel = secondaryActionLabel,
            Left = left,
            Right = right
        };
    }

    private static string BuildSessionDeviceKey(string? mac, string? id)
    {
        var key = !string.IsNullOrWhiteSpace(mac) ? mac! : (id ?? string.Empty);
        return key.Trim().ToUpperInvariant();
    }

    /// <summary>这台设备在本次 GUI 会话里是否连过。</summary>
    private bool WasConnectedThisSession(DeviceVm device)
    {
        return _sessionConnectedDeviceKeys.Contains(BuildSessionDeviceKey(device.Mac, device.Id));
    }

    private DeviceReadinessState BuildDeviceReadinessState(string title, DeviceVm? device)
    {
        // 本次会话从没连过 → 一律显示"未连接"（不受历史保存记录影响）
        if (device is not null && !WasConnectedThisSession(device) && !device.Online)
        {
            device = null;
        }

        if (device is null)
        {
            return new DeviceReadinessState
            {
                Title = title,
                Connection = new StatusBadge("未连接", UiTone.Neutral),
                Firmware = new StatusBadge("未识别", UiTone.Neutral),
                Calibration = new StatusBadge("待校准", UiTone.Warning),
                Usage = new StatusBadge("未就绪", UiTone.Neutral),
                Detail = "还没有识别到这只手的设备。",
                Meta = "等待接入"
            };
        }

        // 连接状态只看"有没有实时数据"：Wi-Fi 有数据 → WIFI；USB 有数据 → USB；都没有 → 连接断开
        var connection = device.Online && device.WifiActive
            ? new StatusBadge("WIFI", UiTone.Success)
            : device.Online && device.UsbActive
                ? new StatusBadge("USB", UiTone.Info)
                : new StatusBadge("连接断开", UiTone.Warning);

        var firmware = string.IsNullOrWhiteSpace(device.FirmwareVersion)
            ? new StatusBadge("未识别", UiTone.Warning)
            : new StatusBadge(FormatFirmwareVersion(device.FirmwareVersion), UiTone.Success);

        var calibrationReady = IsCalibrationStateReady(device.CalibrationState);
        var calibration = calibrationReady
            ? new StatusBadge("已校准", UiTone.Success)
            : new StatusBadge("待校准", UiTone.Warning);

        var usage = IsDeviceReadyForUse(device)
            ? new StatusBadge("可使用", UiTone.Success)
            : IsDeviceConnected(device)
                ? new StatusBadge("待完成设置", UiTone.Warning)
                : new StatusBadge("未就绪", UiTone.Neutral);

        return new DeviceReadinessState
        {
            Title = title,
            Connection = connection,
            Firmware = firmware,
            Calibration = calibration,
            Usage = usage,
            Detail = string.IsNullOrWhiteSpace(device.Detail) ? device.ConnectionSummary : device.Detail,
            Meta = device.WifiActive
                ? $"WI-FI 实时 · {(device.LastFrameUtc == DateTime.MinValue ? DateTime.Now : device.LastFrameUtc.ToLocalTime()):HH:mm:ss}"
                : device.UsbActive
                    ? $"USB实时 · {(device.LastFrameUtc == DateTime.MinValue ? DateTime.Now : device.LastFrameUtc.ToLocalTime()):HH:mm:ss}"
                    : "当前离线"
        };
    }

    private DiagnosticsDashboardState BuildDiagnosticsDashboardState(DeviceVm? leftDevice, DeviceVm? rightDevice)
    {
        var conflict = _vm.ServiceStatus.Contains("冲突", StringComparison.OrdinalIgnoreCase);
        var bridgeRunning = _vm.BridgeStatus.Contains("已启动", StringComparison.OrdinalIgnoreCase);
        var steamVrRunning = _vm.SteamVrStatus.Contains("运行中", StringComparison.OrdinalIgnoreCase);
        var anyOnline = IsDeviceStreaming(leftDevice) || IsDeviceStreaming(rightDevice);
        var anyConnected = IsDeviceConnected(leftDevice) || IsDeviceConnected(rightDevice);

        var kitBadge = conflict
            ? new StatusBadge("发现冲突", UiTone.Danger)
            : bridgeRunning
                ? new StatusBadge("已就绪", UiTone.Success)
                : new StatusBadge("未启动", UiTone.Warning);

        var steamVrBadge = steamVrRunning
            ? new StatusBadge("运行中", UiTone.Success)
            : new StatusBadge("未运行", UiTone.Neutral);

        var deviceCommBadge = anyOnline
            ? new StatusBadge("实时在线", UiTone.Success)
            : anyConnected
                ? new StatusBadge("连接断开", UiTone.Warning)
                : new StatusBadge("未检测到设备", UiTone.Neutral);

        var driverBadge = !_steamVrDriverSnapshot.RuntimeDetected || !_steamVrDriverSnapshot.ToolAvailable
            ? new StatusBadge("未找到运行时", UiTone.Warning)
            : !_steamVrDriverSnapshot.FilesReady
                ? new StatusBadge("当前发行版缺少驱动", UiTone.Warning)
                : !_steamVrDriverSnapshot.Registered
                    ? new StatusBadge("未安装", UiTone.Warning)
                    : _steamVrDriverSnapshot.HasMultipleRegistrations
                        ? new StatusBadge("注册冲突", UiTone.Danger)
                        : _steamVrDriverSnapshot.IsLatest
                            ? new StatusBadge("已安装且最新", UiTone.Success)
                            : new StatusBadge("已安装但需更新", UiTone.Warning);

        return new DiagnosticsDashboardState
        {
            OpenFingerKit = kitBadge,
            SteamVr = steamVrBadge,
            DeviceComm = deviceCommBadge,
            Driver = driverBadge,
            DriverActionLabel = IsSteamVrDriverReady(_steamVrDriverSnapshot) ? "重新安装驱动" : "安装/更新驱动",
            DriverInstalled = _steamVrDriverSnapshot.Registered,
            SteamVrRunning = steamVrRunning,
            OpenFingerKitDetail = conflict
                ? "检测到旧版 service 仍在运行，建议保持由 OpenFinger.Control 接管。"
                : bridgeRunning
                    ? "OpenFingerKit桥接组件已启动。"
                    : "启动后可将手柄输入桥接至手套内\n（暂不支持PICO手柄）",
            SteamVrDetail = steamVrRunning
                ? "SteamVR 已运行，可以直接进入使用流程。"
                : "SteamVR 当前未运行，只有在需要进入使用环境时再启动即可。",
            DeviceCommDetail = anyOnline
                ? "至少一只设备正在持续回传运行时数据。"
                : anyConnected
                    ? "已经识别到设备连接，但运行时数据还没有开始流动。"
                    : "当前没有检测到可通信的设备。",
            DriverDetail = BuildSteamVrDriverDetail(_steamVrDriverSnapshot),
            FriendlyLog = BuildFriendlyLogText(),
            RawLog = BuildCombinedLogText(),
            ProMode = _vm.ProMode,
            ControllerStyle = BuildControllerStyleDashboardState()
        };
    }

    private FirmwareDashboardState BuildFirmwareDashboardState()
    {
        var package = ResolveSelectedFirmwarePackage();
        var currentDeviceTitle = _vm.SelectedDevice?.DisplayName ?? "未选择设备";
        var currentDeviceDetail = _vm.SelectedDevice is null
            ? "可以直接选择串口刷写，也可以先在设备页选择目标设备。"
            : $"{_vm.SelectedDevice.Status} · {_vm.SelectedDevice.ConnectionSummary}";

        return new FirmwareDashboardState
        {
            SelectedDeviceTitle = currentDeviceTitle,
            SelectedDeviceDetail = currentDeviceDetail,
            CatalogStatus = _vm.FirmwareCatalogStatus,
            CurrentFirmwareText = BuildDetectedFirmwareSummary(),
            TargetFirmwareText = BuildPendingFirmwareSummary(),
            BootHint = package?.BootHint ?? FirmwareTargetCatalog.Get(_vm.FirmwareTarget).BootHint,
            ProgressText = _vm.StatusLine,
            Busy = _firmwareBusy,
            ProMode = _vm.ProMode
        };
    }

    private string ResolveFirmwareTargetForDevice(DeviceVm? device)
    {
        if (device is null)
        {
            return FirmwareTargetCatalog.NormalizeTarget(_config.Firmware.Target);
        }

        if (!string.IsNullOrWhiteSpace(device.BoardTarget))
        {
            return FirmwareTargetCatalog.NormalizeTarget(device.BoardTarget);
        }

        var saved = _config.Devices.FirstOrDefault(item =>
            (!string.IsNullOrWhiteSpace(device.Mac) && string.Equals(item.Mac, device.Mac, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(device.SerialPort) && string.Equals(item.SerialPort, device.SerialPort, StringComparison.OrdinalIgnoreCase))
            || string.Equals(item.Name, device.DisplayName, StringComparison.OrdinalIgnoreCase));
        if (saved is not null && !string.IsNullOrWhiteSpace(saved.BoardTarget))
        {
            return FirmwareTargetCatalog.NormalizeTarget(saved.BoardTarget);
        }

        return FirmwareTargetCatalog.NormalizeTarget(_config.Firmware.Target);
    }

    private void UpdateChromeStatus(HomeDashboardState state, DeviceVm? leftDevice, DeviceVm? rightDevice)
    {
        StatusReadyDot.Fill = UiTonePalette.Accent(state.Overall.Tone);
        StatusReadyText.Text = state.Overall.Text;
        StatusReadyText.Foreground = UiTonePalette.Text(state.Overall.Tone);

        CompactLeftBadgeBorder.Background = UiTonePalette.Background(state.Left.Usage.Tone);
        CompactLeftStatusText.Text = state.Left.Usage.Text;
        CompactLeftStatusText.Foreground = UiTonePalette.Text(state.Left.Usage.Tone);

        CompactRightBadgeBorder.Background = UiTonePalette.Background(state.Right.Usage.Tone);
        CompactRightStatusText.Text = state.Right.Usage.Text;
        CompactRightStatusText.Foreground = UiTonePalette.Text(state.Right.Usage.Tone);
    }

    private static Brush CreateBrush(string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        return brush;
    }

    private static string TrimStatusPrefix(string? status)
    {
        return (status ?? string.Empty)
            .Replace("service: ", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("SteamVR: ", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("bridge: ", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("vrserver: ", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim();
    }

    private static string GetDeviceStatusText(DeviceVm? device)
    {
        return string.IsNullOrWhiteSpace(device?.Status) ? "离线" : device.Status;
    }

    private static string GetDeviceHeadline(DeviceVm? device)
    {
        return string.IsNullOrWhiteSpace(device?.ConnectionSummary) ? "未检测到设备" : device.ConnectionSummary;
    }

    private static string GetWifiStateText(DeviceVm? device)
    {
        if (device is null)
        {
            return "--";
        }

        if (device.WifiStatus.Contains("在线", StringComparison.OrdinalIgnoreCase)
            || device.WifiStatus.Contains("已连接", StringComparison.OrdinalIgnoreCase))
        {
            return "已连接";
        }

        return "未连接";
    }

    private string GetPacketRateText(DeviceVm? device)
    {
        return IsDeviceStreaming(device) ? $"{_config.Runtime.PublishHz} Hz" : "-- Hz";
    }

    private static string GetFirmwareStateText(DeviceVm? device)
    {
        if (device is null)
        {
            return "--";
        }

        var status = GetDeviceStatusText(device);
        if (status.Contains("追踪关闭", StringComparison.OrdinalIgnoreCase))
        {
            return "追踪关闭";
        }

        if (status.Contains("在线", StringComparison.OrdinalIgnoreCase))
        {
            return "在线";
        }

        if (device.UsbStatus.Contains("已连接", StringComparison.OrdinalIgnoreCase)
            || device.WifiStatus.Contains("已连接", StringComparison.OrdinalIgnoreCase))
        {
            return "待机";
        }

        return "离线";
    }

    private static bool IsDeviceStreaming(DeviceVm? device)
    {
        var status = GetDeviceStatusText(device);
        return status.Contains("在线", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsDeviceConnected(DeviceVm? device)
    {
        if (device is null)
        {
            return false;
        }

        return IsDeviceStreaming(device)
            || device.WifiStatus.Contains("已连接", StringComparison.OrdinalIgnoreCase)
            || device.WifiStatus.Contains("在线", StringComparison.OrdinalIgnoreCase)
            || device.UsbStatus.Contains("已连接", StringComparison.OrdinalIgnoreCase);
    }

    private static StatusVisual ResolveDeviceVisual(DeviceVm? device)
    {
        var status = GetDeviceStatusText(device);
        if (status.Contains("追踪关闭", StringComparison.OrdinalIgnoreCase))
        {
            return WarningVisual;
        }

        if (status.Contains("在线", StringComparison.OrdinalIgnoreCase))
        {
            return SuccessVisual;
        }

        if (status.Contains("Wi-Fi 已连接", StringComparison.OrdinalIgnoreCase)
            || status.Contains("USB 已连接", StringComparison.OrdinalIgnoreCase)
            || IsDeviceConnected(device))
        {
            return ConnectedVisual;
        }

        return OfflineVisual;
    }

    private static StatusVisual ResolveWifiVisual(DeviceVm? device)
    {
        if (device is null)
        {
            return OfflineVisual;
        }

        if (device.WifiStatus.Contains("在线", StringComparison.OrdinalIgnoreCase))
        {
            return SuccessVisual;
        }

        if (device.WifiStatus.Contains("已连接", StringComparison.OrdinalIgnoreCase))
        {
            return ConnectedVisual;
        }

        return OfflineVisual;
    }

    private static StatusVisual ResolveFirmwareVisual(DeviceVm? device)
    {
        return GetFirmwareStateText(device) switch
        {
            "在线" => SuccessVisual,
            "待机" => ConnectedVisual,
            "追踪关闭" => WarningVisual,
            _ => OfflineVisual
        };
    }

    private static StatusVisual ResolveServiceVisual(string status)
    {
        var trimmed = TrimStatusPrefix(status);
        if (trimmed.Contains("冲突", StringComparison.OrdinalIgnoreCase))
        {
            return DangerVisual;
        }

        if (trimmed.Contains("已停用", StringComparison.OrdinalIgnoreCase))
        {
            return WarningVisual;
        }

        if (trimmed.Contains("已启动", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("运行中", StringComparison.OrdinalIgnoreCase))
        {
            return SuccessVisual;
        }

        return OfflineVisual;
    }

    private static StatusVisual ResolveBridgeVisual(string status)
    {
        var trimmed = TrimStatusPrefix(status);
        if (trimmed.Contains("已启动", StringComparison.OrdinalIgnoreCase))
        {
            return SuccessVisual;
        }

        if (trimmed.Contains("未启动", StringComparison.OrdinalIgnoreCase))
        {
            return OfflineVisual;
        }

        return WarningVisual;
    }

    private static StatusVisual ResolveLegacyVisual(string serviceStatus)
    {
        return serviceStatus.Contains("已停用", StringComparison.OrdinalIgnoreCase)
            ? WarningVisual
            : DangerVisual;
    }

    private static StatusVisual ResolveRuntimeVisual(string status)
    {
        return TrimStatusPrefix(status).Contains("运行中", StringComparison.OrdinalIgnoreCase)
            ? SuccessVisual
            : OfflineVisual;
    }

    private static (StatusVisual Visual, string Text) ResolveOverallStatus(DeviceVm? leftDevice, DeviceVm? rightDevice, StatusVisual serviceVisual, StatusVisual bridgeVisual)
    {
        var activeCount = 0;
        if (IsDeviceStreaming(leftDevice))
        {
            activeCount++;
        }

        if (IsDeviceStreaming(rightDevice))
        {
            activeCount++;
        }

        if (activeCount > 0)
        {
            return (SuccessVisual, activeCount == 2 ? "系统处于双手在线状态" : "系统处于单手在线状态");
        }

        var connectedCount = 0;
        if (IsDeviceConnected(leftDevice))
        {
            connectedCount++;
        }

        if (IsDeviceConnected(rightDevice))
        {
            connectedCount++;
        }

        if (connectedCount > 0)
        {
            return (ConnectedVisual, connectedCount == 2 ? "双手已连接，等待运行时数据" : "已有设备连接，等待运行时数据");
        }

        if (ReferenceEquals(serviceVisual, DangerVisual) || ReferenceEquals(bridgeVisual, WarningVisual))
        {
            return (WarningVisual, "当前没有在线追踪器");
        }

        return (OfflineVisual, "当前没有在线追踪器");
    }

    private string BuildCombinedLogText()
    {
        var builder = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(_vm.ServiceLog))
        {
            builder.AppendLine("[Service]");
            builder.AppendLine(_vm.ServiceLog.Trim());
            builder.AppendLine();
        }

        var runtimeLog = _runtimeLines.IsEmpty
            ? string.Empty
            : string.Join(Environment.NewLine, _runtimeLines.ToArray());
        if (!string.IsNullOrWhiteSpace(runtimeLog))
        {
            builder.AppendLine("[UDP / ADC]");
            builder.AppendLine(runtimeLog.Trim());
            builder.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(_vm.FirmwareOutput))
        {
            builder.AppendLine("[Firmware]");
            builder.AppendLine(_vm.FirmwareOutput.Trim());
        }

        return builder.ToString().Trim();
    }

    private string BuildFriendlyLogText()
    {
        var builder = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(_vm.StatusLine))
        {
            builder.AppendLine(_vm.StatusLine.Trim());
        }

        if (!string.IsNullOrWhiteSpace(_vm.LastSeenRuntime))
        {
            if (builder.Length > 0)
            {
                builder.AppendLine();
            }

            builder.AppendLine(_vm.LastSeenRuntime.Trim());
        }

        if (!string.IsNullOrWhiteSpace(_vm.FirmwareFriendlyOutput))
        {
            if (builder.Length > 0)
            {
                builder.AppendLine();
            }

            builder.AppendLine(_vm.FirmwareFriendlyOutput.Trim());
        }

        return builder.ToString().Trim();
    }

    private void ResetFirmwareLogs()
    {
        _vm.FirmwareFriendlyOutput = string.Empty;
        _vm.FirmwareOutput = string.Empty;
    }

    internal void AppendFriendlyFirmwareLine(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        var line = $"[{DateTime.Now:HH:mm:ss}] {message.Trim()}";
        _vm.FirmwareFriendlyOutput = string.IsNullOrWhiteSpace(_vm.FirmwareFriendlyOutput)
            ? line
            : $"{_vm.FirmwareFriendlyOutput}{Environment.NewLine}{line}";
    }

    private void AppendFirmwareToolPayload(JsonObject payload)
    {
        var output = payload["output"]?.GetValue<string>();
        var stderr = payload["stderr"]?.GetValue<string>();
        if (!string.IsNullOrWhiteSpace(output))
        {
            AppendFirmwareOutput(output + Environment.NewLine);
        }

        if (!string.IsNullOrWhiteSpace(stderr))
        {
            AppendFirmwareOutput(stderr + Environment.NewLine);
        }

        var message = payload["message"]?.GetValue<string>();
        var friendly = TranslateToolMessage(message);
        if (!string.IsNullOrWhiteSpace(friendly))
        {
            AppendFriendlyFirmwareLine(friendly);
        }
    }

    /// <summary>
    /// 把固件工具返回的提示翻成中文；返回 null 表示这条不用显示
    /// （例如刷写成功那条，界面上已经有"固件写入完成"了）。
    /// </summary>
    private static string? TranslateToolMessage(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return null;
        }

        var trimmed = message.Trim();
        return trimmed.ToLowerInvariant() switch
        {
            "firmware package flashed" => null,
            "固件包刷写完成" => null,
            "firmware package flash failed" => "固件包刷写失败",
            "device verified" => "设备已验证",
            "ports listed" => "串口列表已刷新",
            "firmware built" => "固件编译完成",
            "firmware built and flashed" => "固件编译并刷写完成",
            _ => trimmed
        };
    }

    private FirmwarePackageVm? ResolveSelectedFirmwarePackage()
    {
        if (_vm.SelectedFirmwarePackage is not null)
        {
            return _vm.SelectedFirmwarePackage;
        }

        return _vm.FirmwarePackages.FirstOrDefault();
    }

    /// <summary>
    /// 按当前目标板型重建固件包下拉：S3 只显示 S3 包，C3 只显示 C3 包。
    /// “从外部选择固件…”始终保留。若当前选中的包不属于新板型，自动改选该板型的 POT 包。
    /// </summary>
    private void RebuildVisibleFirmwarePackages()
    {
        // ApplyPackageSelectionDefaults 会回写 _vm.FirmwareTarget，从而再次触发
        // PropertyChanged → 再次进入本函数。没有这个保护会筛两遍，
        // 第二遍按刚被改成的板型筛选，把另一类包又加回来（表现为列表里出现全部包）。
        if (_rebuildingVisiblePackages)
        {
            return;
        }

        _rebuildingVisiblePackages = true;
        try
        {
            RebuildVisibleFirmwarePackagesCore();
        }
        finally
        {
            _rebuildingVisiblePackages = false;
        }
    }

    private void RebuildVisibleFirmwarePackagesCore()
    {
        var target = FirmwareTargetCatalog.NormalizeTarget(_vm.FirmwareTarget);
        var selected = _vm.SelectedFirmwarePackage;

        _vm.VisibleFirmwarePackages.Clear();
        foreach (var package in _vm.FirmwarePackages)
        {
            // 外部选择项与板型无关，始终保留
            if (string.Equals(package.Id, ExternalPackageSentinelId, StringComparison.OrdinalIgnoreCase))
            {
                _vm.VisibleFirmwarePackages.Add(package);
                continue;
            }

            if (string.Equals(FirmwareTargetCatalog.NormalizeTarget(package.Target), target, StringComparison.OrdinalIgnoreCase))
            {
                _vm.VisibleFirmwarePackages.Add(package);
            }
        }

        // 原选中项不在新列表里（比如从 C3 切到 S3），改选该板型的 POT 包
        if (selected is not null
            && _vm.VisibleFirmwarePackages.Any(item => string.Equals(item.Id, selected.Id, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var replacement = _vm.VisibleFirmwarePackages.FirstOrDefault(item =>
                              string.Equals(item.Id, ExternalPackageSentinelId, StringComparison.OrdinalIgnoreCase) is false
                              && item.Id.Contains("-pot-", StringComparison.OrdinalIgnoreCase))
                          ?? _vm.VisibleFirmwarePackages.FirstOrDefault(item =>
                              string.Equals(item.Id, ExternalPackageSentinelId, StringComparison.OrdinalIgnoreCase) is false);
        if (replacement is not null)
        {
            _vm.SelectedFirmwarePackage = replacement;
            _config.Firmware.LastPackageId = replacement.Id;
            _config.Firmware.Target = FirmwareTargetCatalog.NormalizeTarget(replacement.Target);
            _configStore.Save(_config);
        }
    }

    private void SelectRecommendedFirmwarePackage()    {
        if (_vm.FirmwarePackages.Count == 0)
        {
            _vm.SelectedFirmwarePackage = null;
            return;
        }

        var selected = _vm.SelectedFirmwarePackage;
        if (selected is not null && _vm.FirmwarePackages.Any(item => string.Equals(item.Id, selected.Id, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var preferredTarget = ResolveFirmwareTargetForDevice(_vm.SelectedDevice);

        // 目标固件的默认设置是 POT 固件
        var match = _vm.FirmwarePackages.FirstOrDefault(item =>
                        string.Equals(item.Target, preferredTarget, StringComparison.OrdinalIgnoreCase)
                        && item.Id.Contains("-pot-", StringComparison.OrdinalIgnoreCase))
            ?? _vm.FirmwarePackages.FirstOrDefault(item =>
                        string.Equals(item.Target, preferredTarget, StringComparison.OrdinalIgnoreCase))
            ?? _vm.FirmwarePackages.FirstOrDefault(item => string.Equals(item.Id, _config.Firmware.LastPackageId, StringComparison.OrdinalIgnoreCase))
            ?? _vm.FirmwarePackages.FirstOrDefault();
        _vm.SelectedFirmwarePackage = match;
    }

    /// <summary>
    /// 待刷写板子的固件形态是否与所选包一致（POT↔POT、IMU↔IMU）。
    /// 一致时不再用包内默认预设覆盖设备现有 GPIO，改为沿用设备当前接线。
    /// </summary>
    private bool DeviceMatchesPackageType(FirmwarePackageVm package)
    {
        var devicePotOnly = _vm.SelectedDevice?.PotOnly;
        if (devicePotOnly is null)
        {
            return false;   // 设备没上报 pot_only（旧固件）→ 按"不确定"处理，仍用包默认
        }

        var packageIsImu = IsImuFirmwarePackage(package);
        return devicePotOnly.Value != packageIsImu;
    }

    private void ApplyPackageSelectionDefaults(bool forcePackageDefaults = false, bool forceReportRate = false)
    {
        var selected = ResolveSelectedFirmwarePackage();
        if (selected is null)
        {
            _lastAppliedFirmwareDefaultsPackageId = string.Empty;
            _lastAppliedFirmwareDefaultsTarget = string.Empty;
            return;
        }

        var normalizedTarget = FirmwareTargetCatalog.NormalizeTarget(selected.Target);
        var packageChanged = !string.Equals(_lastAppliedFirmwareDefaultsPackageId, selected.Id, StringComparison.OrdinalIgnoreCase);
        var targetChanged = !string.Equals(_lastAppliedFirmwareDefaultsTarget, normalizedTarget, StringComparison.OrdinalIgnoreCase);
        var shouldApplyPackageDefaults = forcePackageDefaults || packageChanged;
        var shouldApplyReportRate = packageChanged
            || targetChanged
            || _vm.FirmwareReportRateHz <= 0
            || (forceReportRate && !_firmwareReportRateUserOverride);

        _config.Firmware.LastPackageId = selected.Id;
        // 目标板型也要落盘：只写 LastPackageId 的话，重启后 Target 还是旧值，
        // 选 C3 包时板型会跳回 S3。
        _config.Firmware.Target = normalizedTarget;
        _vm.FirmwareTarget = normalizedTarget;
        if (!_vm.ProMode)
        {
            try
            {
                var manifest = FirmwareCatalogService.LoadManifestOrThrow(selected.ManifestPath);
                // 同型固件（POT→POT / IMU→IMU）：保留设备当前 GPIO，不用包内默认覆盖
                var keepDevicePins = DeviceMatchesPackageType(selected);
                if (shouldApplyPackageDefaults && manifest.DefaultProfile is not null && !keepDevicePins)
                {
                    _vm.FirmwareThumbPin = manifest.DefaultProfile.ThumbPin;
                    _vm.FirmwareIndexPin = manifest.DefaultProfile.IndexPin;
                    _vm.FirmwareMiddlePin = manifest.DefaultProfile.MiddlePin;
                    _vm.FirmwareRingPin = manifest.DefaultProfile.RingPin;
                    _vm.FirmwarePinkyPin = manifest.DefaultProfile.PinkyPin;
                    _vm.FirmwareTrackingSwitchPin = manifest.DefaultProfile.TrackingSwitchPin;
                    _vm.FirmwareTrackingSwitchMode = manifest.DefaultProfile.TrackingSwitchMode;
                    _vm.FirmwareJoystickVrxPin = manifest.DefaultProfile.JoystickVrxPin;
                    _vm.FirmwareJoystickVryPin = manifest.DefaultProfile.JoystickVryPin;
                    _vm.FirmwareJoystickSwPin = manifest.DefaultProfile.JoystickSwPin;
                    _vm.FirmwareBatteryAdcPin = manifest.DefaultProfile.BatteryAdcPin;
                    _vm.FirmwareBatteryChargePin = manifest.DefaultProfile.BatteryChargePin;
                }

                if (shouldApplyReportRate)
                {
                    SetFirmwareReportRateSilently(
                        manifest.ReportRateHz > 0
                            ? manifest.ReportRateHz
                            : FirmwareTargetCatalog.Get(selected.Target).DefaultReportRateHz,
                        markUserOverride: false);
                }

                _vm.FirmwareVersionTag = manifest.Version;
            }
            catch
            {
                if (shouldApplyReportRate)
                {
                    SetFirmwareReportRateSilently(
                        selected.ReportRateHz > 0
                            ? selected.ReportRateHz
                            : _vm.FirmwareReportRateHz,
                        markUserOverride: false);
                }

                _vm.FirmwareVersionTag = selected.Version;
            }
        }

        RefreshFirmwareTargetOptions(normalizeSelection: true);
        _lastAppliedFirmwareDefaultsPackageId = selected.Id;
        _lastAppliedFirmwareDefaultsTarget = normalizedTarget;
        _configStore.Save(_config);
    }

    private void UpdateFirmwareDetectionFromToolPayload(JsonObject payload)
    {
        var boardTarget = payload["board_target"]?.GetValue<string>();
        var firmwareVersion = payload["firmware_version"]?.GetValue<string>();
        var reportHz = payload["report_hz"]?.GetValue<int?>() ?? 0;
        var normalizedTarget = string.IsNullOrWhiteSpace(boardTarget)
            ? string.Empty
            : FirmwareTargetCatalog.NormalizeTarget(boardTarget);

        // 记下这次确认到的值：后续 RefreshDevicesAsync 会用设备对象里的旧值覆盖检测结果，
        // ApplySelectedDeviceState 优先使用这份缓存，避免界面来回跳。
        _verifiedFirmwarePort = _vm.FirmwarePort ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(firmwareVersion))
        {
            _verifiedFirmwareVersion = firmwareVersion!;
        }

        if (!string.IsNullOrWhiteSpace(normalizedTarget))
        {
            _verifiedFirmwareTarget = normalizedTarget;
        }

        if (reportHz > 0)
        {
            _verifiedFirmwareReportHz = $"{reportHz} Hz";
        }

        if (!string.IsNullOrWhiteSpace(boardTarget))
        {
            _vm.FirmwareDetectedTarget = FirmwareTargetCatalog.Get(boardTarget).Label;
            if (_vm.SelectedDevice is not null)
            {
                _vm.SelectedDevice.BoardTarget = FirmwareTargetCatalog.Get(boardTarget).Label;
            }
        }

        if (!string.IsNullOrWhiteSpace(firmwareVersion))
        {
            _vm.FirmwareDetectedVersion = firmwareVersion!;
            if (_vm.SelectedDevice is not null)
            {
                _vm.SelectedDevice.FirmwareVersion = firmwareVersion!;
            }
        }

        if (reportHz > 0)
        {
            _vm.FirmwareDetectedReportRate = $"{reportHz} Hz";
            if (_vm.SelectedDevice is not null)
            {
                _vm.SelectedDevice.ReportHz = reportHz;
            }
        }

        if (_suspendFirmwareSelectionSync)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(normalizedTarget)
            && !string.Equals(_vm.FirmwareTarget, normalizedTarget, StringComparison.OrdinalIgnoreCase))
        {
            _vm.FirmwareTarget = normalizedTarget;
            return;
        }

        SelectRecommendedFirmwarePackage();
    }

    private string ResolveCalibrationStateForRole(string? role)
    {
        return string.Equals(role, "left", StringComparison.OrdinalIgnoreCase)
            ? ResolveCalibrationState(_config.Hands.Left)
            : string.Equals(role, "right", StringComparison.OrdinalIgnoreCase)
                ? ResolveCalibrationState(_config.Hands.Right)
                : "待校准";
    }

    private static string ResolveCalibrationState(HandConfig hand)
    {
        foreach (var finger in hand.Fingers.Values)
        {
            if (finger.CalibratedOpenRaw < 0 || finger.CalibratedClosedRaw < 0 || finger.CalibratedOpenRaw == finger.CalibratedClosedRaw)
            {
                return "待校准";
            }
        }

        return "已校准";
    }

    private void SyncKnownCalibrationStates()
    {
        foreach (var device in _config.Devices)
        {
            device.CalibrationState = ResolveCalibrationStateForRole(device.SavedRole);
        }

        foreach (var device in _vm.Devices)
        {
            device.CalibrationState = ResolveCalibrationStateForRole(device.Role);
        }
    }

    private static bool IsCalibrationStateReady(string? state)
    {
        return string.Equals(state, "已校准", StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveLastSeenTransport(DiscoveryDevice device)
    {
        if (device.WifiActive)
        {
            return "Wi-Fi 实时";
        }

        if (device.WifiConnected)
        {
            return "Wi-Fi";
        }

        if (device.UsbConnected)
        {
            return "USB";
        }

        return "离线";
    }

    private static string BuildLastSeenText(DiscoveryDevice device)
    {
        var transport = ResolveLastSeenTransport(device);
        return transport == "离线"
            ? "当前离线"
            : $"{transport} · {device.LastSeenUtc.ToLocalTime():HH:mm:ss}";
    }

    private static bool IsDeviceReadyForUse(DeviceVm? device)
    {
        return device is not null
            && IsDeviceStreaming(device)
            && !string.IsNullOrWhiteSpace(device.FirmwareVersion)
            && IsCalibrationStateReady(device.CalibrationState);
    }

    private DeviceVm? ResolveDeviceForSide(string side)
    {
        return _vm.Devices.FirstOrDefault(item => string.Equals(item.Role, side, StringComparison.OrdinalIgnoreCase))
            ?? _vm.Devices.FirstOrDefault(item => string.Equals(item.DisplayName, side, StringComparison.OrdinalIgnoreCase));
    }

    private void AppendLog(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        _serviceLogLines.Enqueue(line);
        while (_serviceLogLines.Count > MaxServiceLogLines)
        {
            _serviceLogLines.Dequeue();
        }

        _vm.ServiceLog = string.Join(Environment.NewLine, _serviceLogLines.Reverse());
    }

    private void AppendFirmwareOutput(string text)
    {
        Dispatcher.Invoke(() => _vm.FirmwareOutput += text);
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(RefreshUiFromState));
    }

    public void SetPinnedStatusLine(string message, double seconds = 8)
    {
        _vm.StatusLine = message;
        _statusLinePinnedUntilUtc = DateTime.UtcNow.AddSeconds(seconds);
        FirmwarePageView.SetProgressText(message);
        RefreshUiFromState();
    }

    private void SetFirmwareBusy(bool busy, string? progressText = null)
    {
        _firmwareBusy = busy;
        FirmwarePageView.SetProgressState(busy, progressText ?? _vm.StatusLine);
    }

    private void SetDeviceActionBusy(bool busy)
    {
        _deviceActionBusy = busy;
    }

    private bool RemoveKnownDevice(DeviceVm device)
    {
        var removed = _config.Devices.RemoveAll(item =>
            (!string.IsNullOrWhiteSpace(device.Mac) && string.Equals(item.Mac, device.Mac, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(device.SerialPort) && string.Equals(item.SerialPort, device.SerialPort, StringComparison.OrdinalIgnoreCase))
            || string.Equals(item.Name, device.DisplayName, StringComparison.OrdinalIgnoreCase));

        if (removed > 0)
        {
            _configStore.Save(_config);
            return true;
        }

        return false;
    }

    private void RemoveVisibleDeviceCard(DeviceVm device)
    {
        var matches = _vm.Devices
            .Where(item =>
                (!string.IsNullOrWhiteSpace(device.Mac) && string.Equals(item.Mac, device.Mac, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(device.SerialPort) && string.Equals(item.SerialPort, device.SerialPort, StringComparison.OrdinalIgnoreCase))
                || string.Equals(item.DisplayName, device.DisplayName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (matches.Count == 0)
        {
            return;
        }

        _suppressSelectedDeviceEvents = true;
        try
        {
            foreach (var match in matches)
            {
                _vm.Devices.Remove(match);
            }

            if (_vm.SelectedDevice is not null && matches.Any(item => string.Equals(item.Id, _vm.SelectedDevice.Id, StringComparison.OrdinalIgnoreCase)))
            {
                _vm.SelectedDevice = _vm.Devices.FirstOrDefault();
            }
        }
        finally
        {
            _suppressSelectedDeviceEvents = false;
        }

        ApplySelectedDeviceState();
        RefreshUiFromState();
    }

    private bool IsSelectedUsbUsable()
    {
        return _vm.SelectedDevice is not null
            && !string.IsNullOrWhiteSpace(_vm.SelectedDevice.SerialPort)
            && _cachedAvailablePorts.Contains(_vm.SelectedDevice.SerialPort, StringComparer.OrdinalIgnoreCase);
    }

    private string GetSelectedCommandTransportLabel()
    {
        if (IsSelectedUsbUsable())
        {
            return $"USB {_vm.SelectedDevice!.SerialPort}";
        }

        return "没有可用的 USB 写入通道";
    }

    private static string DescribeDeviceStatus(SerialStatusDto? status)
    {
        if (status is null)
        {
            return "没有读到设备状态回包。";
        }

        var state = string.IsNullOrWhiteSpace(status.State) ? "unknown" : status.State;
        var message = string.IsNullOrWhiteSpace(status.Message) ? "无附加信息" : status.Message;
        return $"{state} | {message}";
    }

    private string ResolveSideForSourceIp(string sourceIp)
    {
        var heartbeatStatus = GetRecentHeartbeatStatus(null, null, sourceIp, DateTime.UtcNow);
        if (!string.IsNullOrWhiteSpace(heartbeatStatus?.Role))
        {
            return string.Equals(heartbeatStatus.Role, "left", StringComparison.OrdinalIgnoreCase) ? "left" : "right";
        }

        if (sourceIp.StartsWith("usb:", StringComparison.OrdinalIgnoreCase))
        {
            var portName = sourceIp[4..];
            var usbDevice = _vm.Devices.FirstOrDefault(item =>
                string.Equals(item.SerialPort, portName, StringComparison.OrdinalIgnoreCase));
            return string.Equals(usbDevice?.Role, "left", StringComparison.OrdinalIgnoreCase) ? "left" : "right";
        }

        var matched = _config.Devices.FirstOrDefault(item => string.Equals(item.StaIp, sourceIp, StringComparison.OrdinalIgnoreCase));
        var role = matched?.SavedRole ?? matched?.PreferredRole ?? "right";
        return string.Equals(role, "left", StringComparison.OrdinalIgnoreCase) ? "left" : "right";
    }

    private static string GetFingerDisplayName(string finger)
    {
        return finger switch
        {
            "thumb" => "拇指",
            "index" => "食指",
            "middle" => "中指",
            "ring" => "无名指",
            "pinky" => "小指",
            _ => finger
        };
    }

    private void StartUdpMonitor(int port, int forwardPort)
    {
        StopUdpMonitor();
        _udpMonitor = new UdpRuntimeMonitor(port, forwardPort);
        _udpMonitor.PacketReceived += OnPacketReceived;
        _udpMonitor.HeartbeatReceived += OnHeartbeatReceived;
        _udpMonitor.ImuReceived += OnImuReceived;
        _udpMonitor.QuatReceived += OnQuatReceived;
        _udpMonitor.QuatFrameReceived += OnQuatFrameReceived;
    }

    private bool EnsureUdpMonitor(int port, int forwardPort)
    {
        if (_udpMonitor?.Port == port && _udpMonitor?.ForwardPort == forwardPort)
        {
            return true;
        }

        try
        {
            StartUdpMonitor(port, forwardPort);
            return true;
        }
        catch (Exception ex)
        {
            AppendLog($"UDP 监听未启动: {ex.Message}");
            StopUdpMonitor();
            return false;
        }
    }

    private void StopUdpMonitor()
    {
        if (_udpMonitor is null)
        {
            return;
        }

        _udpMonitor.PacketReceived -= OnPacketReceived;
        _udpMonitor.HeartbeatReceived -= OnHeartbeatReceived;
        _udpMonitor.ImuReceived -= OnImuReceived;
        _udpMonitor.QuatReceived -= OnQuatReceived;
        _udpMonitor.QuatFrameReceived -= OnQuatFrameReceived;
        _udpMonitor.Dispose();
        _udpMonitor = null;
    }

    private void SyncUdpMonitorMode()
    {
        EnsureUdpMonitor(_config.Runtime.DeviceUdpPort, _config.Service.RawInputUdpPort);
        EnsureRuntimePublisher(_config.Runtime.LocalRuntimeUdpPort);
        EnsureFingerTestPublisher(FingerTestRuntimePort);
        PublishRuntimeFrame();
        UpdateProcessStatus();
    }

    private void RefreshProcessStatusIfNeeded(DateTime nowUtc, bool forceRefresh = false)
    {
        if (!forceRefresh && (nowUtc - _lastProcessStatusRefreshUtc) < ProcessStatusRefreshInterval)
        {
            return;
        }

        UpdateProcessStatus();
        _lastProcessStatusRefreshUtc = nowUtc;
    }

    private async Task<IReadOnlyList<string>> GetAvailablePortsSnapshotAsync(DateTime nowUtc, bool forceRefresh = false)
    {
        if (!forceRefresh
            && (nowUtc - _lastPortInventoryRefreshUtc) < PortInventoryCacheTtl)
        {
            return _cachedAvailablePorts;
        }

        await _portInventoryLock.WaitAsync();
        try
        {
            if (!forceRefresh
                && (nowUtc - _lastPortInventoryRefreshUtc) < PortInventoryCacheTtl)
            {
                return _cachedAvailablePorts;
            }

            var ports = await Task.Run(FirmwareTools.EnumeratePorts);
            _cachedAvailablePorts = ports;
            _lastPortInventoryRefreshUtc = DateTime.UtcNow;
            return _cachedAvailablePorts;
        }
        finally
        {
            _portInventoryLock.Release();
        }
    }

    private static SerialStatusDto? GetCachedSerialStatus(
        string port,
        DateTime nowUtc,
        IReadOnlyDictionary<string, SerialStatusDto> statusByPort,
        IReadOnlyDictionary<string, DateTime> seenByPort)
    {
        if (!statusByPort.TryGetValue(port, out var status))
        {
            return null;
        }

        return seenByPort.TryGetValue(port, out var seenAtUtc) && (nowUtc - seenAtUtc) <= SerialStatusCacheTtl
            ? status
            : null;
    }

    private static async Task<SerialProbeResult> ProbeSerialPortAsync(
        string port,
        bool shouldProbeSerialNow,
        DateTime nowUtc,
        IReadOnlyDictionary<string, SerialStatusDto> statusByPort,
        IReadOnlyDictionary<string, DateTime> seenByPort)
    {
        var status = !shouldProbeSerialNow
            ? GetCachedSerialStatus(port, nowUtc, statusByPort, seenByPort)
            : null;
        if (status is not null)
        {
            return new SerialProbeResult
            {
                Port = port,
                Status = status
            };
        }

        if (!shouldProbeSerialNow)
        {
            return new SerialProbeResult
            {
                Port = port
            };
        }

        try
        {
            status = await OpenFingerWire.QuerySerialStatusAsync(port);
            return new SerialProbeResult
            {
                Port = port,
                Status = status
            };
        }
        catch (Exception ex)
        {
            return new SerialProbeResult
            {
                Port = port,
                ErrorMessage = ShouldLogSerialFailure(port, ex) ? $"Serial {port}: {ex.Message}" : null
            };
        }
    }

    private static async Task<Dictionary<string, ReachabilityProbeResult>> ProbeReachabilityBatchAsync(
        IEnumerable<string> candidates,
        DateTime nowUtc,
        IReadOnlyDictionary<string, bool> reachableByIp,
        IReadOnlyDictionary<string, DateTime> seenByIp,
        bool allowActiveProbe)
    {
        var results = new Dictionary<string, ReachabilityProbeResult>(StringComparer.OrdinalIgnoreCase);
        var pending = new List<Task<ReachabilityProbeResult>>();

        foreach (var candidate in candidates)
        {
            var normalized = NormalizeStaIp(candidate);
            if (string.IsNullOrWhiteSpace(normalized) || results.ContainsKey(normalized))
            {
                continue;
            }

            if (reachableByIp.TryGetValue(normalized, out var cached)
                && seenByIp.TryGetValue(normalized, out var seenAtUtc)
                && (nowUtc - seenAtUtc) <= WifiReachabilityCacheTtl)
            {
                results[normalized] = new ReachabilityProbeResult
                {
                    Ip = normalized,
                    Reachable = cached,
                    SeenUtc = seenAtUtc
                };
                continue;
            }

            if (!allowActiveProbe)
            {
                results[normalized] = new ReachabilityProbeResult
                {
                    Ip = normalized,
                    Reachable = false,
                    SeenUtc = nowUtc
                };
                continue;
            }

            pending.Add(ProbeReachabilityAsync(normalized));
        }

        if (pending.Count > 0)
        {
            foreach (var result in await Task.WhenAll(pending))
            {
                results[result.Ip] = result;
            }
        }

        return results;
    }

    private static async Task<ReachabilityProbeResult> ProbeReachabilityAsync(string ip)
    {
        var reachable = false;
        try
        {
            using var ping = new Ping();
            reachable = (await ping.SendPingAsync(ip, 250)).Status == IPStatus.Success;
        }
        catch
        {
        }

        if (!reachable)
        {
            reachable = await Task.Run(() => TryResolveArp(ip));
        }

        return new ReachabilityProbeResult
        {
            Ip = ip,
            Reachable = reachable,
            SeenUtc = DateTime.UtcNow
        };
    }

    private static bool GetReachabilityValue(IReadOnlyDictionary<string, ReachabilityProbeResult> results, string? ip)
    {
        var normalized = NormalizeStaIp(ip);
        return !string.IsNullOrWhiteSpace(normalized)
            && results.TryGetValue(normalized, out var probe)
            && probe.Reachable;
    }

    private void RequestDashboardRefresh(DateTime nowUtc, bool forceRefresh = false)
    {
        if (!forceRefresh && (nowUtc - _lastDashboardUiRefreshUtc) < DashboardUiRefreshInterval)
        {
            return;
        }

        _lastDashboardUiRefreshUtc = nowUtc;
        RefreshUiFromState();
    }

    private async Task<string> WaitForFirmwarePortReadyAsync(string? preferredPort, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        Exception? lastError = null;

        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(600);
            await RefreshPortsAsync(ignoreFirmwareBusy: true);
            // 只强探目标串口（以前是全口强探：无关的 COM1/3/4 每个都要等 4.5 秒超时）
            await RefreshDevicesAsync(ignoreFirmwareBusy: true, forceSerialProbe: false, forceProbePort: preferredPort);
            var nowUtc = DateTime.UtcNow;

            foreach (var candidate in BuildFirmwarePortCandidates(preferredPort))
            {
                try
                {
                    var status = await OpenFingerWire.QuerySerialStatusAsync(candidate);
                    _vm.FirmwarePort = candidate;
                    if (status is not null)
                    {
                        CacheSerialStatus(candidate, status, DateTime.UtcNow);
                    }

                    return candidate;
                }
                catch (Exception ex) when (IsTransientSerialPortUnavailable(ex) || IsDeviceNotAnswering(ex))
                {
                    // 设备刚重启还没起来（不回 OFSTATUS）也继续等，别一失败就退出
                    lastError = ex;
                }
            }
        }

        if (lastError is not null)
        {
            throw new InvalidOperationException($"设备重启后串口仍未就绪：{lastError.Message}", lastError);
        }

        throw new InvalidOperationException("设备重启后没有等到可用串口。");
    }

    private IEnumerable<string> BuildFirmwarePortCandidates(string? preferredPort)
    {
        var yielded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string? port)
        {
            if (string.IsNullOrWhiteSpace(port) || yielded.Contains(port))
            {
                return;
            }

            if (_cachedAvailablePorts.Contains(port, StringComparer.OrdinalIgnoreCase)
                || _vm.FirmwarePorts.Any(item => string.Equals(item.Value, port, StringComparison.OrdinalIgnoreCase)))
            {
                yielded.Add(port);
            }
        }

        Add(preferredPort);
        Add(_vm.FirmwarePort);
        Add(_vm.SelectedDevice?.SerialPort);

        foreach (var option in _vm.FirmwarePorts
                     .OrderByDescending(item => _firmwarePortArrivedUtc.TryGetValue(item.Value, out var arrivedUtc) ? arrivedUtc : DateTime.MinValue)
                     .ThenBy(item => item.Value, StringComparer.OrdinalIgnoreCase))
        {
            Add(option.Value);
        }

        foreach (var port in _cachedAvailablePorts)
        {
            Add(port);
        }

        return yielded;
    }

    private async Task SendRuntimeConfigWithRetryAsync(string initialPort, string command)
    {
        Exception? lastError = null;
        var port = initialPort;
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            try
            {
                PauseUsbRuntimeReader(TimeSpan.FromSeconds(6));   // 让出串口
                await OpenFingerWire.SendSerialCommandAsync(port, command);
                return;
            }
            catch (Exception ex) when (IsTransientSerialPortUnavailable(ex))
            {
                lastError = ex;
                AppendFriendlyFirmwareLine($"串口 {port} 正在重连，准备第 {attempt + 1} 次尝试...");
                port = await WaitForFirmwarePortReadyAsync(port, TimeSpan.FromSeconds(6));
            }
        }

        throw new InvalidOperationException(lastError?.Message ?? $"无法重新打开串口 {port}。", lastError);
    }

    /// <summary>设备没回 OFSTATUS：说明刚重启还没起来，属于"再等等就会好"的情况。</summary>
    private static bool IsDeviceNotAnswering(Exception ex)
    {
        return ex is InvalidOperationException
            && ex.Message.Contains("did not answer OFSTATUS", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsTransientSerialPortUnavailable(Exception ex)
    {
        var message = ex.Message;
        return ex is UnauthorizedAccessException
            || ex is JsonException
            || message.Contains("Access to the path", StringComparison.OrdinalIgnoreCase)
            || message.Contains("denied", StringComparison.OrdinalIgnoreCase)
            || message.Contains("used by another process", StringComparison.OrdinalIgnoreCase)
            || message.Contains("The port is closed", StringComparison.OrdinalIgnoreCase)
            || message.Contains("Could not find file", StringComparison.OrdinalIgnoreCase)
            || message.Contains("The device attached to the system is not functioning", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsTransientFirmwareVerifyFailure(string? message)
    {
        var text = message ?? string.Empty;
        return text.Contains("device did not answer OFSTATUS", StringComparison.OrdinalIgnoreCase)
            || text.Contains("did not answer", StringComparison.OrdinalIgnoreCase)
            || text.Contains("invalid start of a value", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Access to the path", StringComparison.OrdinalIgnoreCase)
            || text.Contains("denied", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Could not find file", StringComparison.OrdinalIgnoreCase)
            || text.Contains("The device attached to the system is not functioning", StringComparison.OrdinalIgnoreCase);
    }


    /// <summary>
    /// 用"最近 3 秒内有没有 UDP 数据"实时刷新设备的在线状态，
    /// 让首页/设备页在设备连上或断开 Wi-Fi 时立刻变化（原来要等设备刷新，最慢 18 秒）。
    /// </summary>
    private void SyncDeviceOnlineStateFromRuntime()
    {
        var nowUtc = DateTime.UtcNow;
        var changed = false;

        // 迟滞：有数据立刻算在线；连续 4 秒没有任何数据才判离线（避免弱网丢包导致状态闪动）
        var onlineWindow = TimeSpan.FromSeconds(1.5);
        var offlineGrace = TimeSpan.FromSeconds(4);

        foreach (var device in _vm.Devices)
        {
            var wifiFrame = !string.IsNullOrWhiteSpace(device.StaIp)
                            && _udpSeenByIp.TryGetValue(device.StaIp, out var udpSeen)
                            && (nowUtc - udpSeen) <= onlineWindow;

            // 心跳（OFHB，1 秒一次）也算活着，避免"没开追踪就没有数据帧"时被误判离线
            if (!wifiFrame && !string.IsNullOrWhiteSpace(device.StaIp)
                && GetRecentHeartbeatStatus(device.Mac, device.DisplayName, device.StaIp, nowUtc) is not null)
            {
                wifiFrame = true;
            }

            var usbFrame = !string.IsNullOrWhiteSpace(device.SerialPort)
                           && string.Equals(_usbRuntimeReader.CurrentPort, device.SerialPort, StringComparison.OrdinalIgnoreCase)
                           && (nowUtc - _lastUsbFrameUtc) <= onlineWindow;

            if (wifiFrame || usbFrame)
            {
                device.LastFrameUtc = nowUtc;
            }

            // 在线 = 刚有数据，或 4 秒宽限期内还认为是连着（迟滞）
            var online = (nowUtc - device.LastFrameUtc) <= offlineGrace;
            var wifiActive = online && wifiFrame;
            var usbActive = online && usbFrame;

            if (device.Online == online
                && device.WifiActive == wifiActive
                && device.UsbActive == usbActive)
            {
                continue;
            }

            device.Online = online;
            device.WifiActive = wifiActive;
            device.UsbActive = usbActive;
            changed = true;
        }

        if (changed)
        {
            RefreshUiFromState();
        }
    }

    private void FlushRuntimeUi()
    {
        // 固定节奏给驱动推送运行时帧：驱动侧只认 180ms 内的新帧，
        // 之前只在数据到达时发（2~3 帧/秒），手部角色就会反复被抢回/释放。
        PublishRuntimeFrame();

        // 按键卡片必须挂在周期性刷新上：RefreshUiFromState 是事件驱动的，按键不会触发它。
        CalibrationPageView.UpdateButtonStates(
            GetPhysicalButtonFlags("left"),
            GetPhysicalButtonFlags("right"));
        // IMU 固件不发 OFADC，FingerRuntimeVm.Bend 恒为 0，预览必须直接吃 IMU 的 curl，
        // 否则"IMU 模式下弯曲手指但模型不动"。splay（左右张开）同理，只有 IMU 才有。
        var previewImuSide = ResolveImuHandSide();
        var previewImuFresh = HasFreshImuPose()
                              && string.Equals(previewImuSide, "right", StringComparison.OrdinalIgnoreCase);
        var previewImuCurls = previewImuFresh ? (IReadOnlyList<double>)_imuCurl : null;
        var previewImuSplays = previewImuFresh ? (IReadOnlyList<double>)_imuSplay : null;
        PreviewPageView?.UpdateHand(_vm.RightFingers, previewImuCurls, previewImuSplays);

        // 在线/离线状态按"最近 3 秒有没有 UDP 数据"实时反映，不用等 3 秒一次的设备刷新
        SyncDeviceOnlineStateFromRuntime();

        // USB 直连提示：USB 端口能打开（正在读串口）且 Wi-Fi 没在传数据
        var usbPortOpen = !string.IsNullOrWhiteSpace(_usbRuntimeReader.CurrentPort);
        var wifiStreaming = (DateTime.UtcNow - _lastUdpFrameUtc).TotalSeconds < 2
                            || _vm.Devices.Any(item => item.WifiActive);
        CalibrationPageView?.SetUsbFallbackVisible(usbPortOpen && !wifiStreaming);

        int imuAx, imuAy, imuAz, imuGx, imuGy, imuGz;
        DateTime imuUtc;
        lock (_imuLock)
        {
            imuAx = _imuAx; imuAy = _imuAy; imuAz = _imuAz;
            imuGx = _imuGx; imuGy = _imuGy; imuGz = _imuGz;
            imuUtc = _imuUpdatedUtc;
        }


        var quatW = new double[6];
        var quatX = new double[6];
        var quatY = new double[6];
        var quatZ = new double[6];
        var quatSeen = new bool[6];
        var quatAge = new double[6];
        lock (_quatLock)
        {
            var now = DateTime.UtcNow;
            for (var i = 0; i < 6; i++)
            {
                quatW[i] = _quatW[i];
                quatX[i] = _quatX[i];
                quatY[i] = _quatY[i];
                quatZ[i] = _quatZ[i];
                quatSeen[i] = _quatSeen[i];
                quatAge[i] = _quatUpdatedUtc[i] == DateTime.MinValue
                    ? double.MaxValue
                    : (now - _quatUpdatedUtc[i]).TotalSeconds;
            }
        }

        ImuPageView?.UpdatePoses(quatW, quatX, quatY, quatZ, quatSeen, quatAge,
            _imuSensorCount,
            _imuFrameUtc == DateTime.MinValue ? double.MaxValue : (DateTime.UtcNow - _imuFrameUtc).TotalSeconds);
        ImuPageView?.UpdateCurlDiagnostics(_imuCurlRawDeg, _imuCurl, _imuCurlRangeDeg);
        ImuPageView?.UpdateFingertipPositions(BuildFingerTipResults());
        UpdateVrControllerCard(DateTime.UtcNow);

        UpdateImuHandPreview();
        if (Interlocked.Exchange(ref _runtimeUiDirty, 0) == 0)
        {
            return;
        }

        string sourceIp;
        string side;
        int mask;
        bool? trackingEnabled;
        int? joystickRawX;
        int? joystickRawY;
        bool? joystickPressed;
        DateTime packetUtc;
        lock (_latestRuntimePacketLock)
        {
            sourceIp = _latestRuntimeSourceIp;
            side = _latestRuntimeSide;
            mask = _latestRuntimeMask;
            trackingEnabled = _latestRuntimeTrackingEnabled;
            joystickRawX = _latestRuntimeJoystickRawX;
            joystickRawY = _latestRuntimeJoystickRawY;
            joystickPressed = _latestRuntimeJoystickPressed;
            packetUtc = _latestRuntimePacketUtc;
        }

        if (string.IsNullOrWhiteSpace(sourceIp) || packetUtc == DateTime.MinValue)
        {
            return;
        }

        _udpSeenByIp[sourceIp] = packetUtc;
        _runtimeSeenBySide[side] = packetUtc;
        if (trackingEnabled.HasValue)
        {
            _trackingEnabledBySide[side] = trackingEnabled.Value;
            if (trackingEnabled.Value)
            {
                _trackingDisabledSinceBySide.Remove(side);
            }
            else if (!_trackingDisabledSinceBySide.ContainsKey(side))
            {
                _trackingDisabledSinceBySide[side] = packetUtc;
            }
        }

        UpdateRuntimeFingerViewModels("left", _vm.LeftFingers);
        UpdateRuntimeFingerViewModels("right", _vm.RightFingers);
        UpdateRuntimeJoystickViewModel("left", _vm.LeftJoystick);
        UpdateRuntimeJoystickViewModel("right", _vm.RightJoystick);

        var joystickText = joystickRawX.HasValue || joystickRawY.HasValue || joystickPressed.HasValue
            ? $"  摇杆={joystickRawX?.ToString() ?? "-"}/{joystickRawY?.ToString() ?? "-"}"
            : string.Empty;
        _vm.LastSeenRuntime = $"最近 UDP: {sourceIp}  mask={mask}{joystickText}  {packetUtc.ToLocalTime():HH:mm:ss}";
        if (!_suspendRawLogUiUpdates
            && StatusPageView.Visibility == Visibility.Visible
            && (packetUtc - _lastRawLogUiUpdateUtc) >= RawLogUiUpdateInterval)
        {
            _lastRawLogUiUpdateUtc = packetUtc;
            _vm.RawPacketLog = string.Join(Environment.NewLine, _runtimeLines);
        }

        if (CalibrationPageView.Visibility == Visibility.Visible)
        {
            CalibrationPageView.RefreshFingerCards(_vm.LeftFingers, _vm.RightFingers, _vm.LeftJoystick, _vm.RightJoystick);
        }

        RequestDashboardRefresh(packetUtc);
    }

    private bool ShouldDeferFullDeviceRefresh(DateTime nowUtc, bool forceSerialProbe, bool hasRecentRuntimeData)
    {
        if (forceSerialProbe || !hasRecentRuntimeData)
        {
            return false;
        }

        var refreshWindow = DevicesPageView.Visibility == Visibility.Visible
            || FirmwarePageView.Visibility == Visibility.Visible
            || StatusPageView.Visibility == Visibility.Visible
            ? VisiblePageRefreshWhileRuntimeActive
            : FullDeviceRefreshWhileRuntimeActive;

        return _lastFullDeviceRefreshUtc != DateTime.MinValue
            && (nowUtc - _lastFullDeviceRefreshUtc) < refreshWindow;
    }

    private void UpdateRuntimeFingerViewModels(string side, ObservableCollection<FingerRuntimeVm> target)
    {
        var runtimeCache = SnapshotRuntimeCache(side);
        for (var i = 0; i < target.Count && i < FingerNames.Length; i++)
        {
            var raw = runtimeCache.Raws[i];
            var active = runtimeCache.PacketActive[i];
            var finger = target[i];
            finger.Raw = raw;
            finger.Bend = runtimeCache.FilteredBends[i];
            finger.PacketActive = active;
            finger.Name = FingerNames[i];
            finger.DisplayName = GetFingerDisplayName(FingerNames[i]);
            if (active && raw >= 0)
            {
                finger.MinRaw = finger.MinRaw < 0 ? raw : Math.Min(finger.MinRaw, raw);
                finger.MaxRaw = finger.MaxRaw < 0 ? raw : Math.Max(finger.MaxRaw, raw);
            }
        }
    }

    private void UpdateRuntimeJoystickViewModel(string side, JoystickRuntimeVm target)
    {
        var runtimeCache = SnapshotRuntimeCache(side);
        var hasAxis = runtimeCache.JoystickRawX >= 0 || runtimeCache.JoystickRawY >= 0;
        var hasSwitch = runtimeCache.JoystickPressed.HasValue;
        var settings = GetJoystickSettings(side);
        var rawAxisX = NormalizeJoystickAxis(side, true, runtimeCache.JoystickRawX);
        var rawAxisY = NormalizeJoystickAxis(side, false, runtimeCache.JoystickRawY);
        var orientedAxis = JoystickOrientationCatalog.Apply(settings.Orientation, rawAxisX, rawAxisY);
        target.Available = hasAxis || hasSwitch;
        target.RawX = runtimeCache.JoystickRawX;
        target.RawY = runtimeCache.JoystickRawY;
        target.SwitchPressed = runtimeCache.JoystickPressed;
        target.AxisX = Math.Clamp(orientedAxis.X, -1.0, 1.0);
        target.AxisY = Math.Clamp(orientedAxis.Y, -1.0, 1.0);
    }

    private void EnsureRuntimePublisher(int port)
    {
        if (_runtimePublisher is null)
        {
            _runtimePublisher = new RuntimeFramePublisher(port);
            return;
        }

        if (_runtimePublisher.Port != port)
        {
            _runtimePublisher.UpdatePort(port);
        }
    }

    private void StopRuntimePublisher()
    {
        _runtimePublisher?.Dispose();
        _runtimePublisher = null;
    }

    private void EnsureFingerTestPublisher(int port)
    {
        if (_fingerTestPublisher is null)
        {
            _fingerTestPublisher = new RuntimeFramePublisher(port);
            return;
        }

        if (_fingerTestPublisher.Port != port)
        {
            _fingerTestPublisher.UpdatePort(port);
        }
    }

    private void StopFingerTestPublisher()
    {
        _fingerTestPublisher?.Dispose();
        _fingerTestPublisher = null;
    }

    private void UpdateRuntimeCache(string side, int[] raws, int mask, bool? trackingEnabled, int? joystickRawX, int? joystickRawY, bool? joystickPressed, DateTime nowUtc)
    {
        lock (_runtimeCacheLock)
        {
            if (!_runtimeCacheBySide.TryGetValue(side, out var cache))
            {
                cache = new RuntimeSideCache();
                _runtimeCacheBySide[side] = cache;
            }

            cache.LastSeenUtc = nowUtc;
            if (trackingEnabled.HasValue)
            {
                cache.TrackingEnabled = trackingEnabled.Value;
                if (trackingEnabled.Value)
                {
                    cache.TrackingDisabledSinceUtc = DateTime.MinValue;
                }
                else if (cache.TrackingDisabledSinceUtc == DateTime.MinValue)
                {
                    cache.TrackingDisabledSinceUtc = nowUtc;
                }
            }

            for (var i = 0; i < 5; i++)
            {
                cache.Raws[i] = i < raws.Length ? raws[i] : -1;
                cache.PacketActive[i] = (mask & (1 << i)) != 0;
                cache.FilteredBends[i] = ComputeFilteredBend(side, FingerNames[i], cache, i, cache.Raws[i], cache.PacketActive[i]);
            }

            cache.JoystickRawX = joystickRawX ?? -1;
            cache.JoystickRawY = joystickRawY ?? -1;
            cache.JoystickPressed = joystickPressed;
        }
    }

    private RuntimeSideCache SnapshotRuntimeCache(string side)
    {
        lock (_runtimeCacheLock)
        {
            if (!_runtimeCacheBySide.TryGetValue(side, out var cache))
            {
                return new RuntimeSideCache();
            }

            var snapshot = new RuntimeSideCache
            {
                LastSeenUtc = cache.LastSeenUtc,
                TrackingEnabled = cache.TrackingEnabled,
                TrackingDisabledSinceUtc = cache.TrackingDisabledSinceUtc
            };
            Array.Copy(cache.Raws, snapshot.Raws, cache.Raws.Length);
            Array.Copy(cache.PacketActive, snapshot.PacketActive, cache.PacketActive.Length);
            Array.Copy(cache.FilteredBends, snapshot.FilteredBends, cache.FilteredBends.Length);
            Array.Copy(cache.FilterInitialized, snapshot.FilterInitialized, cache.FilterInitialized.Length);
            snapshot.JoystickRawX = cache.JoystickRawX;
            snapshot.JoystickRawY = cache.JoystickRawY;
            snapshot.JoystickPressed = cache.JoystickPressed;
            return snapshot;
        }
    }

    private void PublishRuntimeFrame()
    {
        if (_runtimePublisher is null && _fingerTestPublisher is null)
        {
            return;
        }

        _runtimePublisher?.BeginBatch();
        _fingerTestPublisher?.BeginBatch();

        var leftCache = SnapshotRuntimeCache("left");
        var rightCache = SnapshotRuntimeCache("right");
        var leftPresent = ResolveRuntimeHandPresent("left", leftCache);
        var rightPresent = ResolveRuntimeHandPresent("right", rightCache);
        var leftStale = ResolveRuntimeHandStale(leftCache);
        var rightStale = ResolveRuntimeHandStale(rightCache);
        var leftBends = BuildHandBends("left", leftCache);
        var rightBends = BuildHandBends("right", rightCache);
        var leftJoystickState = BuildJoystickRuntimeState("left", leftCache);
        var rightJoystickState = BuildJoystickRuntimeState("right", rightCache);
        UpdateImuSplay();
        var leftGestureButtons = EvaluateGestureButtons("left", leftPresent, leftStale, leftBends);
        var rightGestureButtons = EvaluateGestureButtons("right", rightPresent, rightStale, rightBends);

        _runtimePublisher?.UpdatePoseOffset("left", _config.PoseOffsets.Left);
        _runtimePublisher?.UpdatePoseOffset("right", _config.PoseOffsets.Right);
        _fingerTestPublisher?.UpdatePoseOffset("left", _config.PoseOffsets.Left);
        _fingerTestPublisher?.UpdatePoseOffset("right", _config.PoseOffsets.Right);

        _runtimePublisher?.UpdateHand("left", leftPresent, leftStale, leftBends);
        var imuSide = ResolveImuHandSide();
        var imuFresh = HasFreshImuPose();

        // IMU 固件没有电位器：有姿态数据时用 IMU 的 curl 直接驱动弯曲
        if (imuFresh && string.Equals(imuSide, "left", StringComparison.OrdinalIgnoreCase))
        {
            for (var i = 0; i < _imuCurl.Length && i < leftBends.Count; i++)
            {
                leftBends[i] = _imuCurl[i];
            }
        }
        else if (imuFresh)
        {
            for (var i = 0; i < _imuCurl.Length && i < rightBends.Count; i++)
            {
                rightBends[i] = _imuCurl[i];
            }
        }

        _runtimePublisher?.UpdateHand(
            "left",
            leftPresent,
            leftStale,
            leftBends,
            string.Equals(imuSide, "left", StringComparison.OrdinalIgnoreCase) ? _imuSplay : null);
        _runtimePublisher?.UpdateHand("right", rightPresent, rightStale, rightBends,
            string.Equals(imuSide, "right", StringComparison.OrdinalIgnoreCase) ? _imuSplay : null);
        _runtimePublisher?.UpdateJoystick("left", leftJoystickState.Available, leftJoystickState.AxisX, leftJoystickState.AxisY, leftJoystickState.Pressed, leftJoystickState.Touched, leftJoystickState.AxisMode, leftJoystickState.ClickAction);
        _runtimePublisher?.UpdateJoystick("right", rightJoystickState.Available, rightJoystickState.AxisX, rightJoystickState.AxisY, rightJoystickState.Pressed, rightJoystickState.Touched, rightJoystickState.AxisMode, rightJoystickState.ClickAction);
        // 物理按键与手势按键取或：任意一路按下都算按下。
        var leftPhysicalButtons = GetPhysicalButtonFlags("left");
        var rightPhysicalButtons = GetPhysicalButtonFlags("right");
        _runtimePublisher?.UpdateVirtualButtons(
            "left",
            leftGestureButtons.TriggerClick,
            leftGestureButtons.GripClick,
            leftGestureButtons.PrimaryClick || (leftPhysicalButtons & 2) != 0,
            leftGestureButtons.SecondaryClick || (leftPhysicalButtons & 4) != 0,
            leftGestureButtons.SystemClick || (leftPhysicalButtons & 1) != 0);
        _runtimePublisher?.UpdateVirtualButtons(
            "right",
            rightGestureButtons.TriggerClick,
            rightGestureButtons.GripClick,
            rightGestureButtons.PrimaryClick || (rightPhysicalButtons & 2) != 0,
            rightGestureButtons.SecondaryClick || (rightPhysicalButtons & 4) != 0,
            rightGestureButtons.SystemClick || (rightPhysicalButtons & 1) != 0);
        _fingerTestPublisher?.UpdateHand("left", leftPresent, leftStale, leftBends);
        _fingerTestPublisher?.UpdateHand("right", rightPresent, rightStale, rightBends);
        _fingerTestPublisher?.UpdateJoystick("left", leftJoystickState.Available, leftJoystickState.AxisX, leftJoystickState.AxisY, leftJoystickState.Pressed, leftJoystickState.Touched, leftJoystickState.AxisMode, leftJoystickState.ClickAction);
        _fingerTestPublisher?.UpdateJoystick("right", rightJoystickState.Available, rightJoystickState.AxisX, rightJoystickState.AxisY, rightJoystickState.Pressed, rightJoystickState.Touched, rightJoystickState.AxisMode, rightJoystickState.ClickAction);
        _fingerTestPublisher?.UpdateVirtualButtons("left", leftGestureButtons.TriggerClick, leftGestureButtons.GripClick, leftGestureButtons.PrimaryClick, leftGestureButtons.SecondaryClick, leftGestureButtons.SystemClick);
        _fingerTestPublisher?.UpdateVirtualButtons("right", rightGestureButtons.TriggerClick, rightGestureButtons.GripClick, rightGestureButtons.PrimaryClick, rightGestureButtons.SecondaryClick, rightGestureButtons.SystemClick);

        _runtimePublisher?.EndBatch();
        _fingerTestPublisher?.EndBatch();
    }

    /// <summary>IMU 固件不发 OFADC 包，只能靠四元数判断手是否在场。</summary>
    /// <summary>当前设备在设置里配置的是哪只手（left / right）。IMU 数据跟着这只手走。</summary>
    private string ResolveImuHandSide()
    {
        var role = _vm.SelectedDevice?.Role;
        if (string.IsNullOrWhiteSpace(role) && _vm.Devices.Count > 0)
        {
            role = _vm.Devices[0].Role;
        }

        if (string.IsNullOrWhiteSpace(role))
        {
            role = _config.Devices.FirstOrDefault()?.SavedRole;
        }

        role = (role ?? string.Empty).Trim().ToLowerInvariant();
        return role == "left" ? "left" : "right";
    }

    private bool HasFreshImuPose()
    {
        return _quatSeen[0] && (DateTime.UtcNow - _quatUpdatedUtc[0]).TotalSeconds <= 2.0;
    }

    private bool ResolveRuntimeHandPresent(string side, RuntimeSideCache cache)
    {
        // IMU 模式：手背有姿态数据就认为这只手在线（否则永远注册不上 SteamVR 设备）
        if (string.Equals(side, ResolveImuHandSide(), StringComparison.OrdinalIgnoreCase) && HasFreshImuPose())
        {
            return true;
        }

        if (!cache.TrackingEnabled)
        {
            if (cache.TrackingDisabledSinceUtc != DateTime.MinValue
                && (DateTime.UtcNow - cache.TrackingDisabledSinceUtc) >= TrackingDisableGrace)
            {
                return false;
            }
        }

        if (cache.LastSeenUtc != DateTime.MinValue
            && (DateTime.UtcNow - cache.LastSeenUtc) <= RuntimePresentFreshFor)
        {
            return true;
        }

        // 这里不能再回退到 cache.PacketActive / Raws：那是上一包留下的快照，
        // 手机关流后它永远保持"有数据"，会让旧手的虚拟控制器一直挂着（SteamVR 显示启用中）。
        // 在线与否只认"这只手最近 5 秒有没有收到过数据"。
        return false;
    }

    private bool ResolveRuntimeHandStale(RuntimeSideCache cache)
    {
        if (HasFreshImuPose())
        {
            return false;
        }

        return cache.LastSeenUtc == DateTime.MinValue
            || (DateTime.UtcNow - cache.LastSeenUtc) > RuntimeStaleAfter;
    }

    private double ComputeFilteredBend(string side, string fingerName, RuntimeSideCache cache, int index, int raw, bool active)
    {
        if (!active || raw < 0)
        {
            cache.FilterInitialized[index] = false;
            return 0.0;
        }

        var measurement = ComputeMeasuredBend(side, fingerName, raw, active);
        if (!cache.FilterInitialized[index])
        {
            cache.FilteredBends[index] = measurement;
            cache.FilterInitialized[index] = true;
            return measurement;
        }

        var tuning = _config.AlgorithmTuning;
        var fingerConfig = GetFingerConfig(side, fingerName);
        var alpha = fingerConfig?.SmoothingAlpha ?? tuning.SmoothingAlpha;
        var antiShakeLevel = (int)Math.Round(tuning.AntiShakeLevel);
        var deadband = antiShakeLevel switch
        {
            <= 1 => 0.0,
            2 => 0.01,
            _ => 0.02
        };

        var previous = cache.FilteredBends[index];
        var delta = measurement - previous;
        if (Math.Abs(delta) <= deadband)
        {
            return previous;
        }

        var adaptiveGain = Math.Clamp(
            alpha + (tuning.KalmanQ * 4.0) + (Math.Abs(delta) * (0.35 + (tuning.KalmanQ * 6.0))),
            0.02,
            1.0);
        return previous + ((measurement - previous) * adaptiveGain);
    }

    private double ComputeMeasuredBend(string side, string fingerName, int raw, bool active)
    {
        if (!active || raw < 0)
        {
            return 0.0;
        }

        var fingerConfig = GetFingerConfig(side, fingerName);
        var normalized = Math.Clamp(raw / (double)Math.Max(1, _config.AdcMax), 0.0, 1.0);

        if (fingerConfig is not null
            && fingerConfig.CalibratedOpenRaw >= 0
            && fingerConfig.CalibratedClosedRaw >= 0
            && fingerConfig.CalibratedOpenRaw != fingerConfig.CalibratedClosedRaw)
        {
            var denom = fingerConfig.CalibratedClosedRaw - fingerConfig.CalibratedOpenRaw;
            if (Math.Abs(denom) > 0.5)
            {
                normalized = Math.Clamp((raw - fingerConfig.CalibratedOpenRaw) / (double)denom, 0.0, 1.0);
            }
        }

        var tuning = _config.AlgorithmTuning;
        var deadzone = fingerConfig?.Deadzone ?? (tuning.DeadzonePercent / 100.0);
        normalized = ApplyDeadzone(normalized, deadzone);
        normalized = ApplySensitivityCurve(normalized, tuning.SensitivityLevel);
        return Math.Clamp(normalized, 0.0, 1.0);
    }

    private void RefreshDisplayedBends(bool resetFilters = false)
    {
        if (resetFilters)
        {
            ResetRuntimeFilters();
        }

        ApplyFingerConfigState("left", _vm.LeftFingers);
        ApplyFingerConfigState("right", _vm.RightFingers);
        RecomputeDisplayedBendsForSide("left", _vm.LeftFingers);
        RecomputeDisplayedBendsForSide("right", _vm.RightFingers);
    }

    private void RecomputeDisplayedBendsForSide(string side, ObservableCollection<FingerRuntimeVm> fingers)
    {
        var cache = SnapshotRuntimeCache(side);
        for (var i = 0; i < fingers.Count; i++)
        {
            var finger = fingers[i];
            finger.Bend = i < cache.FilteredBends.Length && cache.FilterInitialized[i]
                ? cache.FilteredBends[i]
                : ComputeMeasuredBend(side, finger.Name, finger.Raw, finger.PacketActive);
        }
    }

    private void ResetRuntimeFilters()
    {
        lock (_runtimeCacheLock)
        {
            foreach (var entry in _runtimeCacheBySide)
            {
                Array.Clear(entry.Value.FilterInitialized, 0, entry.Value.FilterInitialized.Length);
                for (var i = 0; i < FingerNames.Length; i++)
                {
                    entry.Value.FilteredBends[i] = ComputeFilteredBend(
                        entry.Key,
                        FingerNames[i],
                        entry.Value,
                        i,
                        entry.Value.Raws[i],
                        entry.Value.PacketActive[i]);
                }
            }
        }
    }

    private FingerConfig? GetFingerConfig(string side, string fingerName)
    {
        var hand = string.Equals(side, "left", StringComparison.OrdinalIgnoreCase) ? _config.Hands.Left : _config.Hands.Right;
        return hand.Fingers.TryGetValue(fingerName, out var fingerConfig) ? fingerConfig : null;
    }

    private static double ApplyDeadzone(double value, double deadzone)
    {
        deadzone = Math.Clamp(deadzone, 0.0, 0.95);
        if (value <= deadzone)
        {
            return 0.0;
        }

        return Math.Clamp((value - deadzone) / (1.0 - deadzone), 0.0, 1.0);
    }

    private static double ApplySensitivityCurve(double value, double sensitivityLevel)
    {
        var exponent = Math.Round(sensitivityLevel) switch
        {
            <= 1 => 1.25,
            >= 3 => 0.78,
            _ => 1.0
        };
        return Math.Pow(Math.Clamp(value, 0.0, 1.0), exponent);
    }

    private (bool Available, double AxisX, double AxisY, bool Pressed, bool Touched, int AxisMode, int ClickAction) BuildJoystickRuntimeState(string side, RuntimeSideCache cache)
    {
        var settings = GetJoystickSettings(side);
        var available = cache.JoystickRawX >= 0 || cache.JoystickRawY >= 0 || cache.JoystickPressed.HasValue;
        var rawAxisX = NormalizeJoystickAxis(side, true, cache.JoystickRawX);
        var rawAxisY = NormalizeJoystickAxis(side, false, cache.JoystickRawY);
        var orientedAxis = JoystickOrientationCatalog.Apply(settings.Orientation, rawAxisX, rawAxisY);
        var axisX = Math.Clamp(orientedAxis.X, -1.0, 1.0);
        var axisY = Math.Clamp(orientedAxis.Y, -1.0, 1.0);
        var pressed = cache.JoystickPressed == true;
        var touched = pressed || Math.Abs(axisX) >= 0.08 || Math.Abs(axisY) >= 0.08;
        return (
            available,
            axisX,
            axisY,
            pressed,
            touched,
            RuntimeJoystickActionCatalog.AxisModeToId(settings.SteamVrAxisMode),
            RuntimeJoystickActionCatalog.ClickActionToId(settings.SteamVrClickAction));
    }

    private double NormalizeJoystickAxis(string side, bool isXAxis, int raw)
    {
        if (raw < 0)
        {
            return 0.0;
        }

        var settings = GetJoystickSettings(side);
        var max = Math.Max(1, _config.AdcMax);
        var center = isXAxis ? settings.CenterRawX : settings.CenterRawY;
        if (center < 0 || center > max)
        {
            center = max / 2;
        }

        double normalized;
        if (raw >= center)
        {
            normalized = (raw - center) / (double)Math.Max(1, max - center);
        }
        else
        {
            normalized = (raw - center) / (double)Math.Max(1, center);
        }

        normalized = Math.Clamp(normalized, -1.0, 1.0);
        var deadzone = Math.Clamp(settings.DeadzonePercent / 100.0, 0.0, 0.4);
        if (Math.Abs(normalized) <= deadzone)
        {
            return 0.0;
        }

        var signed = Math.Sign(normalized);
        var scaled = (Math.Abs(normalized) - deadzone) / Math.Max(0.01, 1.0 - deadzone);
        return Math.Clamp(signed * scaled, -1.0, 1.0);
    }

    private static void ResetObservedRanges(ObservableCollection<FingerRuntimeVm> fingers)
    {
        foreach (var finger in fingers)
        {
            finger.MinRaw = finger.Raw >= 0 ? finger.Raw : -1;
            finger.MaxRaw = finger.Raw >= 0 ? finger.Raw : -1;
        }
    }

    private static string? FindBridgeExecutable()
    {
        foreach (var path in new[]
        {
            Path.Combine(FirmwareTools.ResolveRepositoryRoot(), "build", "Debug", "openfinger_controller_bridge.exe"),
            Path.Combine(FirmwareTools.ResolveRepositoryRoot(), "build", "Release", "openfinger_controller_bridge.exe")
        })
        {
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    private static bool TrySetSteamVrForwardControllerInputs(bool enabled, out string message)
    {
        message = string.Empty;
        var settingsPath = ResolveSteamVrSettingsPath();
        if (!File.Exists(settingsPath))
        {
            message = "没有找到 steamvr.vrsettings。";
            return false;
        }

        try
        {
            var root = JsonNode.Parse(File.ReadAllText(settingsPath))?.AsObject();
            if (root is null)
            {
                message = "steamvr.vrsettings 解析失败。";
                return false;
            }

            if (root["driver_openfinger"] is not JsonObject section)
            {
                section = new JsonObject();
                root["driver_openfinger"] = section;
            }

            section["forward_controller_inputs"] = enabled;
            File.WriteAllText(settingsPath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
            message = enabled ? "已开启控制器按键转发。" : "已关闭控制器按键转发。";
            return true;
        }
        catch (Exception ex)
        {
            message = $"更新 SteamVR 设置失败: {ex.Message}";
            return false;
        }
    }

    public async Task UpdateSteamVrDriverAsync()
    {
        PruneStaleOpenFingerDriverRegistrations();
        var snapshot = ReadSteamVrDriverSnapshot();
        if (!snapshot.RuntimeDetected || !snapshot.ToolAvailable)
        {
            SetPinnedStatusLine("没有找到 SteamVR 运行时或 vrpathreg.exe，暂时无法安装驱动。", 6);
            return;
        }

        if (!snapshot.FilesReady)
        {
            SetPinnedStatusLine("当前发行版里的 SteamVR 驱动文件不完整，先确认 driver_openfinger.dll 已随发行版一起提供。", 6);
            return;
        }

        try
        {
            foreach (var installedPath in snapshot.RegisteredPaths)
            {
                await RunVrPathRegAsync(snapshot.ToolPath, "removedriver", installedPath);
            }

            await RunVrPathRegAsync(snapshot.ToolPath, "adddriver", snapshot.ExpectedDriverPath);
            _steamVrDriverSnapshot = ReadSteamVrDriverSnapshot();
            RefreshUiFromState();

            var restartHint = _vm.SteamVrStatus.Contains("运行中", StringComparison.OrdinalIgnoreCase)
                ? "请重启 SteamVR 让新驱动生效。"
                : "下次启动 SteamVR 时会直接使用这版驱动。";
            SetPinnedStatusLine($"已完成 SteamVR 驱动更新。{restartHint}", 6);
            MaybeShowTrayNotification("SteamVR 驱动已更新", restartHint, ClientNotificationKind.Driver, Forms.ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            SetPinnedStatusLine($"更新 SteamVR 驱动失败: {ex.Message}", 8);
            MaybeShowTrayNotification("SteamVR 驱动更新失败", ex.Message, ClientNotificationKind.Driver, Forms.ToolTipIcon.Error);
        }
    }

    public async Task RemoveSteamVrDriverAsync()
    {
        var pruned = PruneStaleOpenFingerDriverRegistrations();
        var snapshot = ReadSteamVrDriverSnapshot();
        if (!snapshot.RuntimeDetected || !snapshot.ToolAvailable)
        {
            SetPinnedStatusLine("没有找到 SteamVR 运行时或 vrpathreg.exe，暂时无法移除驱动。", 6);
            return;
        }

        if (snapshot.RegisteredPaths.Count == 0)
        {
            SetPinnedStatusLine(
                pruned > 0
                    ? $"已清理 {pruned} 条指向不存在目录的旧驱动注册。"
                    : "当前没有检测到已注册的 OpenFinger SteamVR 驱动。",
                pruned > 0 ? 6 : 4);

            if (pruned > 0)
            {
                // 先刷新快照字段，否则界面仍按旧的“已注册”状态渲染
                _steamVrDriverSnapshot = ReadSteamVrDriverSnapshot();
                RefreshUiFromState();
            }

            return;
        }

        try
        {
            foreach (var installedPath in snapshot.RegisteredPaths)
            {
                await RunVrPathRegAsync(snapshot.ToolPath, "removedriver", installedPath);
            }

            _steamVrDriverSnapshot = ReadSteamVrDriverSnapshot();
            RefreshUiFromState();

            var restartHint = _vm.SteamVrStatus.Contains("运行中", StringComparison.OrdinalIgnoreCase)
                ? "请重启 SteamVR 让驱动移除生效。"
                : "下次启动 SteamVR 时将不会再加载 OpenFinger 驱动。";
            SetPinnedStatusLine($"已移除 OpenFinger SteamVR 驱动。{restartHint}", 6);
            MaybeShowTrayNotification("SteamVR 驱动已移除", restartHint, ClientNotificationKind.Driver, Forms.ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            SetPinnedStatusLine($"移除 SteamVR 驱动失败: {ex.Message}", 8);
            MaybeShowTrayNotification("SteamVR 驱动移除失败", ex.Message, ClientNotificationKind.Driver, Forms.ToolTipIcon.Error);
        }
    }

    private static async Task RunVrPathRegAsync(string vrPathRegExe, string command, string path)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = vrPathRegExe,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add(command);
        startInfo.ArgumentList.Add(path);

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("无法启动 vrpathreg。");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var output = ((await stdout) + Environment.NewLine + (await stderr)).Trim();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(output) ? $"vrpathreg {command} 失败。" : output);
        }
    }

    private static bool IsSteamVrDriverReady(SteamVrDriverSnapshot snapshot)
    {
        return snapshot.RuntimeDetected
            && snapshot.ToolAvailable
            && snapshot.FilesReady
            && snapshot.Registered
            && snapshot.IsLatest
            && !snapshot.HasMultipleRegistrations;
    }

    private static string BuildSteamVrDriverDetail(SteamVrDriverSnapshot snapshot)
    {
        if (!snapshot.RuntimeDetected)
        {
            return "没有检测到 SteamVR 运行时目录，先确认 SteamVR 已安装。";
        }

        if (!snapshot.ToolAvailable)
        {
            return "找到了 SteamVR 运行时，但没有找到 vrpathreg.exe，暂时无法自动安装驱动。";
        }

        if (!snapshot.FilesReady)
        {
            return $"当前发行版驱动目录不完整：{snapshot.ExpectedDriverPath}";
        }

        if (!snapshot.Registered)
        {
            return $"当前还没有把 OpenFinger 驱动注册到 SteamVR。可安装目录：{snapshot.ExpectedDriverPath}。当前发行版构建：{snapshot.CurrentBuildText}";
        }

        if (snapshot.HasMultipleRegistrations)
        {
            return $"检测到多个 OpenFinger 驱动注册，建议点一次“更新驱动”清理旧目录。当前发现 {snapshot.RegisteredPaths.Count} 个注册。";
        }

        if (!snapshot.IsLatest)
        {
            return $"已注册，但不是当前发行版这版驱动。当前注册：{snapshot.RegisteredDriverPath}。当前发行版：{snapshot.CurrentBuildText}，已注册版本：{snapshot.InstalledBuildText}";
        }

        return $"已安装，且与当前发行版一致。当前目录：{snapshot.RegisteredDriverPath}。驱动构建：{snapshot.InstalledBuildText}";
    }

    private static SteamVrDriverSnapshot ReadSteamVrDriverSnapshot()
    {
        var runtimePath = ResolveSteamVrRuntimePath();
        var configPath = ResolveSteamVrConfigDirectory();
        var toolPath = ResolveVrPathRegExecutable();
        var repositoryRoot = FirmwareTools.ResolveRepositoryRoot();
        var sourceDriverPath = NormalizePathValue(Path.Combine(repositoryRoot, "src", "drivers", "openfinger"));
        var packageDriverPath = NormalizePathValue(Path.Combine(repositoryRoot, "drivers", "openfinger"));
        var bundledDriverPath = NormalizePathValue(Path.Combine(repositoryRoot, "Driver"));
        // 源码树 → 包树 → 便携版/安装器的 Driver/ 目录
        var expectedDriverPath = new[] { sourceDriverPath, packageDriverPath, bundledDriverPath }
            .FirstOrDefault(IsDriverPackageReady) ?? bundledDriverPath;
        var filesReady = IsDriverPackageReady(expectedDriverPath);
        var currentBuildText = GetDriverBuildLabel(expectedDriverPath);

        var registeredPaths = ReadRegisteredExternalDrivers()
            .Where(IsOpenFingerDriverPath)
            .Select(NormalizePathValue)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var registeredDriverPath = registeredPaths.FirstOrDefault() ?? string.Empty;
        var installedBuildText = string.IsNullOrWhiteSpace(registeredDriverPath) ? "--" : GetDriverBuildLabel(registeredDriverPath);
        var currentSignature = filesReady ? BuildDriverSignature(expectedDriverPath) : string.Empty;
        var latest = filesReady
            && registeredPaths.Count == 1
            && registeredPaths.Any(path => string.Equals(BuildDriverSignature(path), currentSignature, StringComparison.OrdinalIgnoreCase));

        return new SteamVrDriverSnapshot
        {
            RuntimeDetected = !string.IsNullOrWhiteSpace(runtimePath),
            ToolAvailable = File.Exists(toolPath),
            FilesReady = filesReady,
            Registered = registeredPaths.Count > 0,
            IsLatest = latest,
            HasMultipleRegistrations = registeredPaths.Count > 1,
            RuntimePath = runtimePath,
            ConfigPath = configPath,
            ToolPath = toolPath,
            ExpectedDriverPath = expectedDriverPath,
            RegisteredDriverPath = registeredDriverPath,
            RegisteredPaths = registeredPaths,
            CurrentBuildText = currentBuildText,
            InstalledBuildText = installedBuildText
        };
    }

    private static string ResolveSteamVrRuntimePath()
    {
        var openVrPaths = TryReadOpenVrPaths();
        var fromPaths = openVrPaths.RuntimePaths.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(fromPaths))
        {
            return fromPaths;
        }

        var steamPath = ResolveSteamInstallPath();
        if (string.IsNullOrWhiteSpace(steamPath))
        {
            return string.Empty;
        }

        var steamVr = Path.Combine(steamPath, "steamapps", "common", "SteamVR");
        return Directory.Exists(steamVr) ? steamVr : string.Empty;
    }

    private static string ResolveSteamVrConfigDirectory()
    {
        var openVrPaths = TryReadOpenVrPaths();
        var fromPaths = openVrPaths.ConfigPaths.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(fromPaths))
        {
            return fromPaths;
        }

        var runtime = ResolveSteamVrRuntimePath();
        if (!string.IsNullOrWhiteSpace(runtime))
        {
            var config = Path.GetFullPath(Path.Combine(runtime, "..", "..", "..", "config"));
            if (Directory.Exists(config))
            {
                return config;
            }
        }

        var steamPath = ResolveSteamInstallPath();
        return string.IsNullOrWhiteSpace(steamPath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "openvr")
            : Path.Combine(steamPath, "config");
    }

    private static string ResolveSteamVrSettingsPath()
    {
        return Path.Combine(ResolveSteamVrConfigDirectory(), "steamvr.vrsettings");
    }

    /// <summary>从注册表读 Steam 安装目录，读不到返回空串。</summary>
    private static string ResolveSteamInstallPath()
    {
        var candidates = new[]
        {
            (Microsoft.Win32.RegistryHive.CurrentUser, @"Software\Valve\Steam"),
            (Microsoft.Win32.RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam"),
            (Microsoft.Win32.RegistryHive.LocalMachine, @"SOFTWARE\Valve\Steam")
        };

        foreach (var (hive, subKey) in candidates)
        {
            try
            {
                using var baseKey = Microsoft.Win32.RegistryKey.OpenBaseKey(hive, Microsoft.Win32.RegistryView.Registry64);
                using var key = baseKey.OpenSubKey(subKey);
                if (key?.GetValue("SteamPath") is string path && !string.IsNullOrWhiteSpace(path))
                {
                    return path.Replace('/', Path.DirectorySeparatorChar);
                }
            }
            catch
            {
                // 没有这个键就继续下一个
            }
        }

        return string.Empty;
    }

    private static string ResolveVrPathRegExecutable()
    {
        var runtimePath = ResolveSteamVrRuntimePath();
        var steamPath = ResolveSteamInstallPath();
        var steamVrFromSteam = string.IsNullOrWhiteSpace(steamPath)
            ? string.Empty
            : Path.Combine(steamPath, "steamapps", "common", "SteamVR");

        foreach (var candidate in new[]
                 {
                     Path.Combine(runtimePath, "bin", "win64", "vrpathreg.exe"),
                     Path.Combine(runtimePath, "bin", "win32", "vrpathreg.exe"),
                     Path.Combine(steamVrFromSteam, "bin", "win64", "vrpathreg.exe"),
                     Path.Combine(steamVrFromSteam, "bin", "win32", "vrpathreg.exe")
                 })
        {
            if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate))
            {
                return candidate;
            }
        }

        return string.Empty;
    }

    private static (IReadOnlyList<string> RuntimePaths, IReadOnlyList<string> ConfigPaths, IReadOnlyList<string> ExternalDrivers) TryReadOpenVrPaths()
    {
        try
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "openvr",
                "openvrpaths.vrpath");
            if (!File.Exists(path))
            {
                return (Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>());
            }

            var root = JsonNode.Parse(File.ReadAllText(path))?.AsObject();
            if (root is null)
            {
                return (Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>());
            }

            return (
                ReadJsonStringArray(root["runtime"]),
                ReadJsonStringArray(root["config"]),
                ReadJsonStringArray(root["external_drivers"]));
        }
        catch
        {
            return (Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>());
        }
    }

    /// <summary>
    /// 清掉 external_drivers 里指向已不存在目录的 OpenFinger 残留注册。
    /// vrpathreg removedriver 对不存在的路径是空操作，只能直接改 openvrpaths.vrpath。
    /// </summary>
    private static int PruneStaleOpenFingerDriverRegistrations()
    {
        try
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "openvr",
                "openvrpaths.vrpath");
            if (!File.Exists(path))
            {
                return 0;
            }

            var root = JsonNode.Parse(File.ReadAllText(path))?.AsObject();
            if (root?["external_drivers"] is not JsonArray drivers)
            {
                return 0;
            }

            var removed = 0;
            for (var i = drivers.Count - 1; i >= 0; i--)
            {
                var value = drivers[i]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(value) || Directory.Exists(value))
                {
                    continue;
                }

                if (!IsOpenFingerDriverPath(value))
                {
                    continue;
                }

                drivers.RemoveAt(i);
                removed++;
            }

            if (removed > 0)
            {
                File.WriteAllText(path, root.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            }

            return removed;
        }
        catch
        {
            return 0;
        }
    }

    private static IReadOnlyList<string> ReadRegisteredExternalDrivers()
    {
        return TryReadOpenVrPaths().ExternalDrivers;
    }

    private static IReadOnlyList<string> ReadJsonStringArray(JsonNode? node)
    {
        if (node is not JsonArray array)
        {
            return Array.Empty<string>();
        }

        return array
            .Select(item => item?.GetValue<string>() ?? string.Empty)
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .ToList();
    }

    private static bool IsOpenFingerDriverPath(string? path)
    {
        var normalized = NormalizePathValue(path);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return false;
        }

        var manifestPath = Path.Combine(normalized, "driver.vrdrivermanifest");
        if (!File.Exists(manifestPath))
        {
            // 目录已被删除的残留注册只能靠路径名判断：
            // 源码树/旧包布局是 ...\openfinger，便携版/安装器布局是 ...\Driver
            if (normalized.EndsWith($"{Path.DirectorySeparatorChar}openfinger", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // 便携版/安装器布局是 ...\Driver：目录已不存在时只能靠名字判断，
            // 目录还在则要求路径里带 openfinger，避免误伤别的驱动。
            return normalized.EndsWith($"{Path.DirectorySeparatorChar}Driver", StringComparison.OrdinalIgnoreCase)
                && (!Directory.Exists(normalized)
                    || normalized.Contains("openfinger", StringComparison.OrdinalIgnoreCase));
        }

        try
        {
            var root = JsonNode.Parse(File.ReadAllText(manifestPath))?.AsObject();
            var name = root?["name"]?.GetValue<string>() ?? string.Empty;
            return string.Equals(name, "openfinger", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return normalized.EndsWith($"{Path.DirectorySeparatorChar}openfinger", StringComparison.OrdinalIgnoreCase)
                || (normalized.EndsWith($"{Path.DirectorySeparatorChar}Driver", StringComparison.OrdinalIgnoreCase)
                    && normalized.Contains("openfinger", StringComparison.OrdinalIgnoreCase));
        }
    }

    private static bool IsDriverPackageReady(string driverRoot)
    {
        return File.Exists(Path.Combine(driverRoot, "driver.vrdrivermanifest"))
            && File.Exists(Path.Combine(driverRoot, "resources", "input", "openfinger_profile.json"))
            && File.Exists(Path.Combine(driverRoot, "bin", "win64", "driver_openfinger.dll"));
    }

    private static string BuildDriverSignature(string driverRoot)
    {
        var files = new[]
        {
            Path.Combine(driverRoot, "driver.vrdrivermanifest"),
            Path.Combine(driverRoot, "resources", "input", "openfinger_profile.json"),
            Path.Combine(driverRoot, "bin", "win64", "driver_openfinger.dll")
        };

        if (files.Any(file => !File.Exists(file)))
        {
            return string.Empty;
        }

        using var sha = SHA256.Create();
        foreach (var file in files)
        {
            var bytes = File.ReadAllBytes(file);
            sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
        }

        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(sha.Hash ?? Array.Empty<byte>());
    }

    private static string GetDriverBuildLabel(string driverRoot)
    {
        var dllPath = Path.Combine(driverRoot, "bin", "win64", "driver_openfinger.dll");
        if (!File.Exists(dllPath))
        {
            return "--";
        }

        try
        {
            var info = FileVersionInfo.GetVersionInfo(dllPath);
            if (!string.IsNullOrWhiteSpace(info.FileVersion))
            {
                return info.FileVersion!;
            }
        }
        catch
        {
        }

        return File.GetLastWriteTime(dllPath).ToString("yyyy-MM-dd HH:mm");
    }

    private static string NormalizePathValue(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        return Path.GetFullPath(path.Trim().Trim('"').TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
    }

    private bool StopServiceIfRunning(out string message)
    {
        message = string.Empty;
        var processes = Process.GetProcessesByName("openfinger_service");
        if (processes.Length == 0)
        {
            return true;
        }

        foreach (var process in processes)
        {
            try
            {
                process.Kill(true);
                process.WaitForExit(2000);
            }
            catch
            {
            }
        }

        message = "已停用 legacy service，手指运行时由 Control 直接发送到 SteamVR。";
        return true;
    }

    private bool EnsureBridgeRunning(out string message)
    {
        message = string.Empty;
        if (IsBridgeRunning())
        {
            return true;
        }

        var exe = FindBridgeExecutable();
        if (string.IsNullOrWhiteSpace(exe))
        {
            message = "没有找到 openfinger_controller_bridge.exe。";
            return false;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
            // OpenFingerKit 是控制台程序：UseShellExecute=true 时必定弹出一个黑框。
            // 改为不经过 shell + CreateNoWindow，可从 GUI 静默启动；桥接自身仍会把日志写入
            // %LOCALAPPDATA%\OpenFinger\openfinger_bridge.log，不依赖控制台也能排查问题。
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        });
        message = "已启动 bridge。";
        return true;
    }

    private bool IsUdpActive(string? ip)
    {
        return !string.IsNullOrWhiteSpace(ip)
            && _udpSeenByIp.TryGetValue(ip, out var lastSeen)
            && (DateTime.UtcNow - lastSeen) <= TimeSpan.FromSeconds(3);
    }

    private async Task<bool> IsWifiReachableAsync(string? ip, DateTime nowUtc)
    {
        var normalized = NormalizeStaIp(ip);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return false;
        }

        if (_wifiReachableByIp.TryGetValue(normalized, out var cached)
            && _wifiReachableSeenByIp.TryGetValue(normalized, out var seenAtUtc)
            && (nowUtc - seenAtUtc) <= WifiReachabilityCacheTtl)
        {
            return cached;
        }

        var reachable = false;
        try
        {
            using var ping = new Ping();
            reachable = (await ping.SendPingAsync(normalized, 250)).Status == IPStatus.Success;
        }
        catch
        {
        }

        if (!reachable)
        {
            reachable = TryResolveArp(normalized);
        }

        _wifiReachableByIp[normalized] = reachable;
        _wifiReachableSeenByIp[normalized] = DateTime.UtcNow;
        return reachable;
    }

    private static bool TryResolveArp(string ip)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        if (!IPAddress.TryParse(ip, out var address) || address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
        {
            return false;
        }

        try
        {
            var bytes = address.GetAddressBytes();
            var destination = bytes[0] | (bytes[1] << 8) | (bytes[2] << 16) | (bytes[3] << 24);
            var macAddr = new byte[6];
            var length = macAddr.Length;
            return SendARP(destination, 0, macAddr, ref length) == 0 && length > 0 && macAddr.Any(value => value != 0);
        }
        catch
        {
            return false;
        }
    }

    private void CacheHeartbeat(string sourceIp, SerialStatusDto status, DateTime seenUtc)
    {
        var normalizedSourceIp = NormalizeStaIp(sourceIp);
        var identityKey = BuildHeartbeatIdentityKey(status.Mac, status.Device, normalizedSourceIp);
        _heartbeatByDeviceKey[identityKey] = new DeviceHeartbeatSnapshot
        {
            SourceIp = normalizedSourceIp,
            Status = status,
            SeenUtc = seenUtc
        };

        var effectiveStaIp = PreferStaIp(status.StaIp, normalizedSourceIp);
        if (!string.IsNullOrWhiteSpace(effectiveStaIp))
        {
            _wifiReachableByIp[effectiveStaIp] = true;
            _wifiReachableSeenByIp[effectiveStaIp] = seenUtc;
        }
    }

    private void PruneHeartbeatCache(DateTime nowUtc)
    {
        foreach (var key in _heartbeatByDeviceKey.Keys.Where(key => (nowUtc - _heartbeatByDeviceKey[key].SeenUtc) > DeviceHeartbeatFreshFor).ToList())
        {
            _heartbeatByDeviceKey.Remove(key);
        }
    }

    private IReadOnlyList<DeviceHeartbeatSnapshot> GetRecentHeartbeats(DateTime nowUtc)
    {
        return _heartbeatByDeviceKey.Values
            .Where(snapshot => (nowUtc - snapshot.SeenUtc) <= DeviceHeartbeatFreshFor)
            .OrderByDescending(snapshot => snapshot.SeenUtc)
            .ToList();
    }

    private SerialStatusDto? GetRecentHeartbeatStatus(string? mac, string? deviceName, string? staIp, DateTime nowUtc)
    {
        return FindRecentHeartbeat(mac, deviceName, staIp, nowUtc)?.Status;
    }

    private DeviceHeartbeatSnapshot? FindRecentHeartbeat(string? mac, string? deviceName, string? staIp, DateTime nowUtc)
    {
        var normalizedIp = NormalizeStaIp(staIp);
        return _heartbeatByDeviceKey.Values
            .Where(snapshot => (nowUtc - snapshot.SeenUtc) <= DeviceHeartbeatFreshFor)
            .OrderByDescending(snapshot => snapshot.SeenUtc)
            .FirstOrDefault(snapshot =>
                (!string.IsNullOrWhiteSpace(mac) && string.Equals(snapshot.Status.Mac, mac, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(deviceName) && string.Equals(snapshot.Status.Device, deviceName, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(normalizedIp) && (
                    string.Equals(snapshot.SourceIp, normalizedIp, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(NormalizeStaIp(snapshot.Status.StaIp), normalizedIp, StringComparison.OrdinalIgnoreCase))));
    }

    private static string BuildHeartbeatIdentityKey(string? mac, string? deviceName, string? sourceIp)
    {
        if (!string.IsNullOrWhiteSpace(mac))
        {
            return $"mac:{mac}";
        }

        if (!string.IsNullOrWhiteSpace(deviceName))
        {
            return $"name:{deviceName}";
        }

        return $"ip:{NormalizeStaIp(sourceIp)}";
    }

    private static bool IsSerialStatusStreaming(SerialStatusDto status)
    {
        return status.AdcStreaming == true
            || string.Equals(status.State, "connected_streaming", StringComparison.OrdinalIgnoreCase)
            || string.Equals(status.State, "streaming", StringComparison.OrdinalIgnoreCase);
    }

    private void PruneSerialStatusCache(DateTime nowUtc)
    {
        foreach (var port in _serialStatusSeenByPort.Keys.ToList())
        {
            if ((nowUtc - _serialStatusSeenByPort[port]) <= SerialStatusCacheTtl)
            {
                continue;
            }

            _serialStatusSeenByPort.Remove(port);
            _serialStatusByPort.Remove(port);
        }
    }

    private SerialStatusDto? GetSavedDeviceCachedStatus(KnownDevice saved, DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(saved.SerialPort))
        {
            return null;
        }

        var status = GetCachedSerialStatus(saved.SerialPort, nowUtc);
        return status is not null && SerialStatusMatchesKnownDevice(saved, status)
            ? status
            : null;
    }

    private DateTime ResolveSavedDeviceLastSeenUtc(string? serialPort, string? staIp, string? mac, string? deviceName, string? role, DateTime nowUtc)
    {
        var normalizedStaIp = NormalizeStaIp(staIp);
        var heartbeat = FindRecentHeartbeat(mac, deviceName, normalizedStaIp, nowUtc);
        if (heartbeat is not null)
        {
            return heartbeat.SeenUtc;
        }

        var normalizedRole = NormalizeRoleForUi(role);
        if (CanUseRoleRuntimeFallback(normalizedRole)
            && _runtimeSeenBySide.TryGetValue(normalizedRole, out var runtimeSeenAtUtc)
            && (nowUtc - runtimeSeenAtUtc) <= RuntimePresentFreshFor)
        {
            return runtimeSeenAtUtc;
        }

        if (!string.IsNullOrWhiteSpace(normalizedStaIp)
            && _udpSeenByIp.TryGetValue(normalizedStaIp, out var udpSeenAtUtc)
            && (nowUtc - udpSeenAtUtc) <= RuntimePresentFreshFor)
        {
            return udpSeenAtUtc;
        }

        if (!string.IsNullOrWhiteSpace(normalizedStaIp)
            && _wifiReachableByIp.TryGetValue(normalizedStaIp, out var reachable)
            && reachable
            && _wifiReachableSeenByIp.TryGetValue(normalizedStaIp, out var wifiSeenAtUtc)
            && (nowUtc - wifiSeenAtUtc) <= WifiReachabilityCacheTtl)
        {
            return wifiSeenAtUtc;
        }

        if (!string.IsNullOrWhiteSpace(serialPort)
            && _serialStatusSeenByPort.TryGetValue(serialPort, out var serialSeenAtUtc)
            && (nowUtc - serialSeenAtUtc) <= SerialStatusCacheTtl
            && GetSavedDeviceCachedStatus(new KnownDevice
            {
                Name = deviceName ?? string.Empty,
                Mac = mac ?? string.Empty,
                SerialPort = serialPort,
                StaIp = normalizedStaIp
            }, nowUtc) is not null)
        {
            return serialSeenAtUtc;
        }

        return nowUtc;
    }

    private bool HasRecentRuntimeData(DateTime nowUtc)
    {
        return _udpSeenByIp.Values.Any(lastSeen => (nowUtc - lastSeen) <= RecentRuntimeForSerialSkip);
    }

    private bool TryGetRecentRuntimeTrackingState(string? side, DateTime nowUtc, out bool trackingEnabled)
    {
        trackingEnabled = true;
        if (string.IsNullOrWhiteSpace(side) || string.Equals(side, "unknown", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!_trackingEnabledBySide.TryGetValue(side, out trackingEnabled))
        {
            return false;
        }

        return _runtimeSeenBySide.TryGetValue(side, out var lastSeen)
            && (nowUtc - lastSeen) <= RuntimePresentFreshFor;
    }

    private bool TryGetRecentRuntimeJoystickState(string? side, DateTime nowUtc, out bool hasLiveInput)
    {
        hasLiveInput = false;
        if (string.IsNullOrWhiteSpace(side) || string.Equals(side, "unknown", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!_runtimeSeenBySide.TryGetValue(side, out var lastSeen) || (nowUtc - lastSeen) > RuntimePresentFreshFor)
        {
            return false;
        }

        var cache = SnapshotRuntimeCache(side);
        hasLiveInput = cache.JoystickRawX >= 0 || cache.JoystickRawY >= 0 || cache.JoystickPressed.HasValue;
        return true;
    }

    private bool CanUseRoleRuntimeFallback(string? role)
    {
        var normalizedRole = NormalizeRoleForUi(role);
        return _config.Devices.Count(item =>
                   string.Equals(NormalizeRoleForUi(item.SavedRole, item.PreferredRole), normalizedRole, StringComparison.OrdinalIgnoreCase))
               <= 1;
    }

    private SerialStatusDto? GetCachedSerialStatus(string port, DateTime nowUtc)
    {
        if (!_serialStatusByPort.TryGetValue(port, out var status))
        {
            return null;
        }

        return _serialStatusSeenByPort.TryGetValue(port, out var seenAtUtc) && (nowUtc - seenAtUtc) <= SerialStatusCacheTtl
            ? status
            : null;
    }

    private void CacheSerialStatus(string port, SerialStatusDto status, DateTime seenAtUtc)
    {
        _serialStatusByPort[port] = status;
        _serialStatusSeenByPort[port] = seenAtUtc;
    }

    /// <summary>
    /// 判断串口探测失败是否值得写进日志。
    /// 只按异常类型/HResult 判断，不匹配消息文本：.NET 的异常消息会随系统语言本地化，
    /// 中文系统上超时是「信号灯超时时间已到」，按英文关键字过滤会漏掉。
    /// </summary>
    private static bool ShouldLogSerialFailure(string port, Exception ex)
    {
        if (string.Equals(port, "COM1", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // ERROR_SEM_TIMEOUT(121) / ERROR_TIMEOUT(1460)：设备没插、或端口被占用时最常见的
        // 打开超时，属于正常的“这个口不是我们的设备”，不需要刷日志。
        const int ErrorSemTimeout = 121;
        const int ErrorTimeout = 1460;
        var code = ex.HResult & 0xFFFF;
        if (code is ErrorSemTimeout or ErrorTimeout)
        {
            return false;
        }

        if (ex is TimeoutException or UnauthorizedAccessException)
        {
            return false;
        }

        // 兜底：仍有部分消息没有稳定错误码，保留原有英文匹配但只作为补充。
        var message = ex.Message;
        return !message.Contains("timed out", StringComparison.OrdinalIgnoreCase)
            && !message.Contains("Access to the path", StringComparison.OrdinalIgnoreCase)
            && !message.Contains("denied", StringComparison.OrdinalIgnoreCase)
            && !message.Contains("Could not find file", StringComparison.OrdinalIgnoreCase)
            && !message.Contains("The device attached to the system is not functioning", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 用最近的心跳把每台设备缺失的字段补齐。
    /// 之前是"先到的链路决定字段"，USB 离线时温度/电量/引脚都会缺；
    /// 这里逐字段补，缺什么补什么，不覆盖已有值。
    /// </summary>
    private void EnrichDevicesFromRecentHeartbeat(List<DiscoveryDevice> devices, DateTime nowUtc)
    {
        foreach (var device in devices)
        {
            var heartbeat = GetRecentHeartbeatStatus(device.Mac, device.DisplayName, device.StaIp, nowUtc);

            if (heartbeat is null)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(device.FirmwareVersion) && !string.IsNullOrWhiteSpace(heartbeat.FirmwareVersion))
            {
                device.FirmwareVersion = heartbeat.FirmwareVersion!;
            }

            if (device.ReportHz <= 0 && heartbeat.ReportHz > 0)
            {
                device.ReportHz = heartbeat.ReportHz;
            }

            if (device.ChipTempC <= 0 && heartbeat.ChipTempC > 0)
            {
                device.ChipTempC = heartbeat.ChipTempC;
            }

            if (!device.BatteryAvailable && heartbeat.BatteryAvailable)
            {
                device.BatteryAvailable = heartbeat.BatteryAvailable;
                device.BatteryPercent = heartbeat.BatteryPercent;
                device.BatteryMillivolts = heartbeat.BatteryMillivolts;
                device.BatteryChargingKnown = heartbeat.BatteryChargingKnown;
                device.BatteryCharging = heartbeat.BatteryCharging;
            }

            if (device.ThumbPin < 0 && heartbeat.ThumbPin >= 0)
            {
                device.ThumbPin = heartbeat.ThumbPin;
                device.IndexPin = heartbeat.IndexPin;
                device.MiddlePin = heartbeat.MiddlePin;
                device.RingPin = heartbeat.RingPin;
                device.PinkyPin = heartbeat.PinkyPin;
                device.JoystickVrxPin = heartbeat.JoystickVrxPin;
                device.JoystickVryPin = heartbeat.JoystickVryPin;
                device.JoystickSwPin = heartbeat.JoystickSwPin;
            }

            if (string.IsNullOrWhiteSpace(device.StaIp) && !string.IsNullOrWhiteSpace(heartbeat.StaIp))
            {
                device.StaIp = heartbeat.StaIp!;
            }

            // 有心跳就说明 Wi-Fi 在线：把在线状态补上（否则温度会因 Online=false 显示 "--"）
            if (IsSerialStatusWifiConnected(heartbeat) || !string.IsNullOrWhiteSpace(heartbeat.StaIp))
            {
                device.WifiConnected = true;
                device.Online = true;
            }

            if (IsSerialStatusStreaming(heartbeat))
            {
                device.WifiActive = true;
            }
        }
    }

    private static List<DiscoveryDevice> MergeDevices(IEnumerable<DiscoveryDevice> devices)
    {
        var merged = new Dictionary<string, DiscoveryDevice>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in devices)
        {
            var key = BuildDeviceKey(device);
            if (!merged.TryGetValue(key, out var existing))
            {
                merged[key] = device;
                continue;
            }

            existing.DisplayName = PreferText(existing.DisplayName, device.DisplayName);
            existing.SerialPort = PreferText(existing.SerialPort, device.SerialPort);
            existing.Mac = PreferText(existing.Mac, device.Mac);
            existing.StaIp = PreferStaIp(device.StaIp, existing.StaIp);
            existing.Role = PreferRole(existing.Role, device.Role);
            existing.State = device.WifiActive ? "wifi_active" : device.WifiConnected ? "wifi_connected" : PreferText(existing.State, device.State);
            existing.Message = PreferDetail(existing, device);
            existing.UdpPort = device.UdpPort != 0 ? device.UdpPort : existing.UdpPort;
            existing.AdcMask = device.AdcMask != 0 ? device.AdcMask : existing.AdcMask;
            existing.BoardTarget = !string.IsNullOrWhiteSpace(device.BoardTarget) ? device.BoardTarget : existing.BoardTarget;
            existing.FirmwareVersion = !string.IsNullOrWhiteSpace(device.FirmwareVersion) ? device.FirmwareVersion : existing.FirmwareVersion;
            existing.ReportHz = device.ReportHz > 0 ? device.ReportHz : existing.ReportHz;
            // 逐字段合并：原先只合并了部分字段，导致「某条链路先到」时温度/电量/引脚全丢
            existing.ThumbPin = device.ThumbPin;
            existing.IndexPin = device.IndexPin;
            existing.MiddlePin = device.MiddlePin;
            existing.RingPin = device.RingPin;
            existing.PinkyPin = device.PinkyPin;
            existing.JoystickVrxPin = device.JoystickVrxPin;
            existing.JoystickVryPin = device.JoystickVryPin;
            existing.JoystickSwPin = device.JoystickSwPin;
            if (device.BatteryAvailable || device.BatteryMillivolts > 0 || device.BatteryPercent >= 0)
            {
                existing.BatteryAvailable = device.BatteryAvailable;
                existing.BatteryPercent = device.BatteryPercent;
                existing.BatteryMillivolts = device.BatteryMillivolts;
                existing.BatteryChargingKnown = device.BatteryChargingKnown;
                existing.BatteryCharging = device.BatteryCharging;
            }

            if (device.ChipTempC > 0)
            {
                existing.ChipTempC = device.ChipTempC;
            }
            existing.WifiConnected |= device.WifiConnected;
            existing.WifiActive |= device.WifiActive;
            existing.UsbConnected |= device.UsbConnected;
            existing.TrackingEnabled &= device.TrackingEnabled;
            // Online 由 SyncDeviceOnlineStateFromRuntime 统一判定（单一数据源）
            existing.LastSeenUtc = existing.LastSeenUtc > device.LastSeenUtc ? existing.LastSeenUtc : device.LastSeenUtc;
        }

        foreach (var item in merged.Values)
        {
            // Online 由 SyncDeviceOnlineStateFromRuntime 统一判定（单一数据源）
        }

        return merged.Values.ToList();
    }

    private static string BuildDeviceKey(DiscoveryDevice device)
    {
        if (!string.IsNullOrWhiteSpace(device.Mac))
        {
            return $"mac:{device.Mac}";
        }

        if (!string.IsNullOrWhiteSpace(device.StaIp))
        {
            return $"ip:{device.StaIp}";
        }

        if (!string.IsNullOrWhiteSpace(device.DisplayName))
        {
            return $"name:{device.DisplayName}";
        }

        if (!string.IsNullOrWhiteSpace(device.SerialPort))
        {
            return $"usb:{device.SerialPort}";
        }

        return $"id:{device.Id}";
    }

    private static string PreferText(string left, string right) => string.IsNullOrWhiteSpace(left) ? right : left;

    private static string PreferRole(string left, string right)
    {
        return string.Equals(left, "unknown", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(right) ? right : left;
    }

    private static string NormalizeRoleForUi(string? primary, string? fallback = null)
    {
        if (string.Equals(primary, "left", StringComparison.OrdinalIgnoreCase))
        {
            return "left";
        }

        if (string.Equals(primary, "right", StringComparison.OrdinalIgnoreCase))
        {
            return "right";
        }

        if (string.Equals(fallback, "left", StringComparison.OrdinalIgnoreCase))
        {
            return "left";
        }

        if (string.Equals(fallback, "right", StringComparison.OrdinalIgnoreCase))
        {
            return "right";
        }

        return "right";
    }

    private DeviceVm? ResolveSelectedDeviceAfterRefresh(string? selectedId, DeviceVm? previous)
    {
        if (!string.IsNullOrWhiteSpace(selectedId))
        {
            var exact = _vm.Devices.FirstOrDefault(item => string.Equals(item.Id, selectedId, StringComparison.OrdinalIgnoreCase));
            if (exact is not null)
            {
                return exact;
            }
        }

        if (previous is not null)
        {
            var samePhysical = _vm.Devices.FirstOrDefault(item =>
                (!string.IsNullOrWhiteSpace(previous.Mac) && string.Equals(item.Mac, previous.Mac, StringComparison.OrdinalIgnoreCase))
                || string.Equals(item.DisplayName, previous.DisplayName, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(previous.SerialPort)
                    && string.Equals(item.SerialPort, previous.SerialPort, StringComparison.OrdinalIgnoreCase)
                    && (string.IsNullOrWhiteSpace(previous.DisplayName)
                        || string.Equals(item.DisplayName, previous.DisplayName, StringComparison.OrdinalIgnoreCase))));
            if (samePhysical is not null)
            {
                return samePhysical;
            }
        }

        return null;
    }

    private static DeviceVm? CloneDeviceIdentity(DeviceVm? source)
    {
        if (source is null)
        {
            return null;
        }

        return new DeviceVm
        {
            Id = source.Id,
            DisplayName = source.DisplayName,
            SerialPort = source.SerialPort,
            Mac = source.Mac,
            StaIp = source.StaIp,
            Role = source.Role
        };
    }

    private static string NormalizeStaIp(string? staIp)
    {
        if (string.IsNullOrWhiteSpace(staIp))
        {
            return string.Empty;
        }

        var text = staIp.Trim();
        if (!IPAddress.TryParse(text, out var parsed) || parsed.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
        {
            return string.Empty;
        }

        return string.Equals(text, "0.0.0.0", StringComparison.OrdinalIgnoreCase) ? string.Empty : text;
    }

    private static string PreferStaIp(string? primary, string? fallback)
    {
        var preferred = NormalizeStaIp(primary);
        return !string.IsNullOrWhiteSpace(preferred) ? preferred : NormalizeStaIp(fallback);
    }

    private static bool IsSerialStatusWifiConnected(SerialStatusDto status)
    {
        return status.WifiConnected == true
            || string.Equals(status.State, "connected", StringComparison.OrdinalIgnoreCase)
            || string.Equals(status.State, "connected_streaming", StringComparison.OrdinalIgnoreCase)
            || string.Equals(status.State, "streaming", StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(status.Message) && status.Message.Contains("wifi connected", StringComparison.OrdinalIgnoreCase));
    }

    private static string PreferDetail(DiscoveryDevice existing, DiscoveryDevice incoming)
    {
        if (incoming.WifiActive || existing.WifiActive)
        {
            return "运行时数据已接入";
        }

        if (incoming.WifiConnected || existing.WifiConnected)
        {
            return "已连接到 Wi-Fi，等待运行时数据";
        }

        if (incoming.UsbConnected || existing.UsbConnected)
        {
            return "USB 已连接，可写入配置";
        }

        return existing.Message;
    }

    private string BuildDeviceMessage(SerialStatusDto status, bool wifiConnected, bool wifiActive)
    {
        if (!wifiActive && wifiConnected && !string.IsNullOrWhiteSpace(status.HostIp) && !OpenFingerWire.IsLocalHostIp(status.HostIp))
        {
            return $"已连上 Wi-Fi，但当前目标主机是 {status.HostIp}，需要重写网络";
        }

        return string.IsNullOrWhiteSpace(status.Message) ? string.Empty : status.Message!;
    }

    private string BuildStatusLabel(DiscoveryDevice device)
    {
        if (device.WifiActive && !device.TrackingEnabled)
        {
            return "在线（追踪关闭）";
        }

        if (device.WifiActive)
        {
            return "在线";
        }

        if (device.WifiConnected)
        {
            return "Wi-Fi 离线";
        }

        if (device.UsbConnected)
        {
            return "USB 已连接";
        }

        return "离线";
    }

    private string BuildDetailText(DiscoveryDevice device)
    {
        if (device.WifiActive && !device.TrackingEnabled)
        {
            return "运行时数据已接入，追踪开关当前关闭";
        }

        if (device.WifiActive)
        {
            return "运行时数据已接入";
        }

        if (device.WifiConnected)
        {
            return string.IsNullOrWhiteSpace(device.Message) ? "已连接到 Wi-Fi，等待运行时数据" : device.Message;
        }

        if (device.UsbConnected)
        {
            return "USB 已连接，等待设备启动或写入配置";
        }

        return string.IsNullOrWhiteSpace(device.Message) ? "未检测到 Wi-Fi 活动" : device.Message;
    }

    /// <summary>
    /// 通过 UDP 把配置命令发给设备（端口 39002）。设备收到后走与串口完全相同的解析逻辑，
    /// 这样改左右手不需要插 USB。
    /// </summary>
    /// <summary>
    /// 通过 Wi-Fi UDP 给设备下发一条配置命令。返回是否真的发出去了，
    /// 以及设备有没有回 "OK"。返回 false 时调用方不要提示"已设置成功"。
    /// </summary>
    /// <summary>
    /// 给所有在线设备发一个轻量心跳（OFPING）。
    /// 设备侧超过 15 秒收不到任何 GUI 包就会进入待机省电；GUI 打开时每 3 秒心跳一次，
    /// 设备就一直保持正常工作功率。
    /// </summary>
    private void PingDevices()
    {
        foreach (var device in _vm.Devices)
        {
            if (string.IsNullOrWhiteSpace(device.StaIp))
            {
                continue;
            }

            try
            {
                using var client = new System.Net.Sockets.UdpClient();
                var bytes = System.Text.Encoding.UTF8.GetBytes("OFPING\n");
                client.Send(bytes, bytes.Length, device.StaIp, 39002);
            }
            catch
            {
                // 心跳失败无所谓，下一次再发
            }
        }
    }

    private bool SendUdpConfig(DeviceVm? device, string command, out string failureReason)
    {
        failureReason = string.Empty;
        if (device is null || string.IsNullOrWhiteSpace(device.StaIp))
        {
            failureReason = "设备没有可用 IP（Wi-Fi 未连接）";
            DebugLog("role", "  UDP 未发送：设备没有可用 IP（Wi-Fi 未连接）");
            return false;
        }

        try
        {
            using var client = new System.Net.Sockets.UdpClient();
            client.Client.ReceiveTimeout = 400;
            var bytes = System.Text.Encoding.UTF8.GetBytes(command + "\n");
            client.Send(bytes, bytes.Length, device.StaIp, 39002);

            // 固件收到后会回 "OK {OFSTATUS json}"；来源不被接受时回 "ERR ..."。
            // 读不到回执只说明没确认，不能当成失败，但要记进日志方便排查。
            var endpoint = new System.Net.IPEndPoint(System.Net.IPAddress.Any, 0);
            string? reply = null;
            try
            {
                var replyBytes = client.Receive(ref endpoint);
                reply = System.Text.Encoding.UTF8.GetString(replyBytes).Trim();
            }
            catch (System.Net.Sockets.SocketException)
            {
                // 超时：命令已发出，但设备没回执。
            }

            if (reply is not null)
            {
                DebugLog("role", $"  UDP 已发送到 {device.StaIp}:39002 → {command}；设备回执 {TruncateForLog(reply, 200)}");
                AppendFriendlyFirmwareLine($"UDP 配置已发送到 {device.StaIp}:39002 → {command}（设备已回执）");
            }
            else
            {
                DebugLog("role", $"  UDP 已发送到 {device.StaIp}:39002 → {command}；没有回执");
                AppendFriendlyFirmwareLine($"UDP 配置已发送到 {device.StaIp}:39002 → {command}（无回执）");
            }

            if (reply is not null && reply.StartsWith("ERR", StringComparison.OrdinalIgnoreCase))
            {
                // 固件现在只接受来自 host_ip 的命令；被拒绝时要让用户看到原因，而不是"设置成功"。
                failureReason = $"设备拒绝了这条命令（{TruncateForLog(reply, 120)}）";
                DebugLog("role", $"  设备拒绝: {TruncateForLog(reply, 200)}");
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            DebugLog("role", $"  UDP 发送失败: {ex.Message}");
            failureReason = $"UDP 发送失败: {ex.Message}";
            SetPinnedStatusLine(failureReason, 8);
            return false;
        }
    }

    private static string TruncateForLog(string text, int max)
    {
        return text.Length <= max ? text : text[..max] + "…";
    }

    /// <summary>临时诊断日志（定位角色保存问题用，问题解决后可删）。</summary>
    public static void DebugLog(string category, string message)
    {
        try
        {
            var dir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenFinger");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(dir, $"debug-{category}.log"),
                $"{DateTime.Now:HH:mm:ss.fff} {message}\n");
        }
        catch
        {
        }
    }

    private string FindSavedRole(string? mac, string? name)
    {
        var saved = FindKnownDevice(mac, name);
        return saved?.SavedRole ?? saved?.PreferredRole ?? "unknown";
    }

    private string FindSavedStaIp(string? mac, string? name, string? serialPort)
    {
        var saved = FindKnownDevice(mac, name, serialPort);
        return NormalizeStaIp(saved?.StaIp);
    }

    private KnownDevice? FindKnownDevice(string? mac, string? name, string? serialPort = null, string? staIp = null)
    {
        if (!string.IsNullOrWhiteSpace(mac))
        {
            var byMac = _config.Devices.FirstOrDefault(item => string.Equals(item.Mac, mac, StringComparison.OrdinalIgnoreCase));
            if (byMac is not null)
            {
                return byMac;
            }
        }

        if (!string.IsNullOrWhiteSpace(name))
        {
            var byName = _config.Devices.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
            if (byName is not null)
            {
                return byName;
            }
        }

        var normalizedStaIp = NormalizeStaIp(staIp);
        if (!string.IsNullOrWhiteSpace(normalizedStaIp))
        {
            var byIp = _config.Devices.FirstOrDefault(item => string.Equals(item.StaIp, normalizedStaIp, StringComparison.OrdinalIgnoreCase));
            if (byIp is not null)
            {
                return byIp;
            }
        }

        if (!string.IsNullOrWhiteSpace(serialPort))
        {
            var serialMatches = _config.Devices
                .Where(item => string.Equals(item.SerialPort, serialPort, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (serialMatches.Count == 1)
            {
                return serialMatches[0];
            }
        }

        return null;
    }

    private static bool SerialStatusMatchesKnownDevice(KnownDevice saved, SerialStatusDto status)
    {
        if (!string.IsNullOrWhiteSpace(saved.Mac) && !string.IsNullOrWhiteSpace(status.Mac))
        {
            return string.Equals(saved.Mac, status.Mac, StringComparison.OrdinalIgnoreCase);
        }

        if (!string.IsNullOrWhiteSpace(saved.Name) && !string.IsNullOrWhiteSpace(status.Device))
        {
            return string.Equals(saved.Name, status.Device, StringComparison.OrdinalIgnoreCase);
        }

        if (!string.IsNullOrWhiteSpace(saved.StaIp) && !string.IsNullOrWhiteSpace(status.StaIp))
        {
            return string.Equals(NormalizeStaIp(saved.StaIp), NormalizeStaIp(status.StaIp), StringComparison.OrdinalIgnoreCase);
        }

        return string.IsNullOrWhiteSpace(saved.Mac)
            && string.IsNullOrWhiteSpace(saved.Name)
            && string.IsNullOrWhiteSpace(saved.StaIp);
    }

    private static bool SamePhysical(DiscoveryDevice current, KnownDevice saved)
    {
        if (!string.IsNullOrWhiteSpace(current.Mac) && string.Equals(current.Mac, saved.Mac, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(current.DisplayName) && string.Equals(current.DisplayName, saved.Name, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(current.SerialPort)
            && string.Equals(current.SerialPort, saved.SerialPort, StringComparison.OrdinalIgnoreCase)
            && (string.IsNullOrWhiteSpace(current.DisplayName)
                || string.IsNullOrWhiteSpace(saved.Name)
                || string.Equals(current.DisplayName, saved.Name, StringComparison.OrdinalIgnoreCase));
    }

    private static bool SamePhysical(DiscoveryDevice current, DeviceHeartbeatSnapshot heartbeat)
    {
        var heartbeatIp = PreferStaIp(heartbeat.Status.StaIp, heartbeat.SourceIp);
        return (!string.IsNullOrWhiteSpace(current.Mac) && string.Equals(current.Mac, heartbeat.Status.Mac, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(current.StaIp) && string.Equals(current.StaIp, heartbeatIp, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(heartbeat.Status.Device) && string.Equals(current.DisplayName, heartbeat.Status.Device, StringComparison.OrdinalIgnoreCase));
    }

    private void UpdateKnownDeviceFromHeartbeat(string sourceIp, SerialStatusDto status)
    {
        var normalizedStaIp = PreferStaIp(status.StaIp, sourceIp);
        var displayName = string.IsNullOrWhiteSpace(status.Device) ? "OpenFinger" : status.Device!;
        var normalizedTarget = string.IsNullOrWhiteSpace(status.BoardTarget) ? string.Empty : FirmwareTargetCatalog.NormalizeTarget(status.BoardTarget);
        var role = string.IsNullOrWhiteSpace(status.Role) ? "unknown" : status.Role!;
        var changed = false;
        var existing = FindKnownDevice(status.Mac, displayName, null, normalizedStaIp);

        if (existing is null)
        {
            existing = new KnownDevice
            {
                Name = displayName,
                Mac = status.Mac ?? string.Empty,
                SerialPort = string.Empty,
                PreferredRole = role,
                SavedRole = role,
                UdpPort = status.UdpPort,
                AdcMask = status.AdcMask,
                BoardTarget = normalizedTarget,
                FirmwareVersion = status.FirmwareVersion ?? string.Empty,
                ReportHz = status.ReportHz,
                ThumbPin = status.ThumbPin,
                IndexPin = status.IndexPin,
                MiddlePin = status.MiddlePin,
                RingPin = status.RingPin,
                PinkyPin = status.PinkyPin,
                JoystickVrxPin = status.JoystickVrxPin,
                JoystickVryPin = status.JoystickVryPin,
                JoystickSwPin = status.JoystickSwPin,
                StaIp = normalizedStaIp,
                CalibrationState = ResolveCalibrationStateForRole(role),
                LastSeenTransport = IsSerialStatusStreaming(status) ? "Wi-Fi 实时" : "Wi-Fi"
            };
            _config.Devices.Add(existing);
            changed = true;
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(normalizedStaIp) && !string.Equals(existing.StaIp, normalizedStaIp, StringComparison.OrdinalIgnoreCase))
            {
                existing.StaIp = normalizedStaIp;
                changed = true;
            }

            if (!string.IsNullOrWhiteSpace(status.Mac) && !string.Equals(existing.Mac, status.Mac, StringComparison.OrdinalIgnoreCase))
            {
                existing.Mac = status.Mac!;
                changed = true;
            }

            if (!string.Equals(existing.Name, displayName, StringComparison.OrdinalIgnoreCase))
            {
                existing.Name = displayName;
                changed = true;
            }

            if (!string.Equals(role, "unknown", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.Equals(existing.PreferredRole, role, StringComparison.OrdinalIgnoreCase))
                {
                    existing.PreferredRole = role;
                    changed = true;
                }

                if (!string.Equals(existing.SavedRole, role, StringComparison.OrdinalIgnoreCase))
                {
                    existing.SavedRole = role;
                    changed = true;
                }
            }

            if (status.UdpPort > 0 && existing.UdpPort != status.UdpPort)
            {
                existing.UdpPort = status.UdpPort;
                changed = true;
            }

            if (status.AdcMask != 0 && existing.AdcMask != status.AdcMask)
            {
                existing.AdcMask = status.AdcMask;
                changed = true;
            }

            if (!string.IsNullOrWhiteSpace(normalizedTarget) && !string.Equals(existing.BoardTarget, normalizedTarget, StringComparison.OrdinalIgnoreCase))
            {
                existing.BoardTarget = normalizedTarget;
                changed = true;
            }

            if (!string.IsNullOrWhiteSpace(status.FirmwareVersion) && !string.Equals(existing.FirmwareVersion, status.FirmwareVersion, StringComparison.Ordinal))
            {
                existing.FirmwareVersion = status.FirmwareVersion!;
                changed = true;
            }

            if (status.ReportHz > 0 && existing.ReportHz != status.ReportHz)
            {
                existing.ReportHz = status.ReportHz;
                changed = true;
            }

            changed |= UpdateKnownDeviceHardwarePins(existing, status);

            var lastSeenTransport = IsSerialStatusStreaming(status) ? "Wi-Fi 实时" : "Wi-Fi";
            if (!string.Equals(existing.LastSeenTransport, lastSeenTransport, StringComparison.OrdinalIgnoreCase))
            {
                existing.LastSeenTransport = lastSeenTransport;
                changed = true;
            }
        }

        if (changed)
        {
            _configStore.Save(_config);
        }
    }

    private void UpdateKnownDeviceFromStatus(DeviceVm device, SerialStatusDto status)
    {
        var normalizedStaIp = PreferStaIp(status.StaIp, device.StaIp);
        var role = string.IsNullOrWhiteSpace(status.Role) ? device.Role : status.Role!;
        var changed = false;
        var existing = FindKnownDevice(device.Mac, device.DisplayName, device.SerialPort, normalizedStaIp);

        if (existing is null)
        {
            existing = new KnownDevice
            {
                Name = device.DisplayName,
                Mac = device.Mac,
                SerialPort = device.SerialPort,
                PreferredRole = role,
                SavedRole = role,
                UdpPort = status.UdpPort != 0 ? status.UdpPort : device.UdpPort,
                AdcMask = status.AdcMask != 0 ? status.AdcMask : device.AdcMask,
                BoardTarget = string.IsNullOrWhiteSpace(status.BoardTarget) ? string.Empty : FirmwareTargetCatalog.NormalizeTarget(status.BoardTarget),
                FirmwareVersion = status.FirmwareVersion ?? string.Empty,
                ReportHz = status.ReportHz,
                ThumbPin = status.ThumbPin,
                IndexPin = status.IndexPin,
                MiddlePin = status.MiddlePin,
                RingPin = status.RingPin,
                PinkyPin = status.PinkyPin,
                JoystickVrxPin = status.JoystickVrxPin,
                JoystickVryPin = status.JoystickVryPin,
                JoystickSwPin = status.JoystickSwPin,
                StaIp = normalizedStaIp,
                CalibrationState = device.CalibrationState,
                LastSeenTransport = device.LastSeenTransport
            };
            _config.Devices.Add(existing);
            changed = true;
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(normalizedStaIp) && !string.Equals(existing.StaIp, normalizedStaIp, StringComparison.OrdinalIgnoreCase))
            {
                existing.StaIp = normalizedStaIp;
                changed = true;
            }

            if (!string.IsNullOrWhiteSpace(status.Role) && !string.Equals(existing.SavedRole, status.Role, StringComparison.OrdinalIgnoreCase))
            {
                existing.PreferredRole = status.Role!;
                existing.SavedRole = status.Role!;
                changed = true;
            }

            if (status.UdpPort != 0 && existing.UdpPort != status.UdpPort)
            {
                existing.UdpPort = status.UdpPort;
                changed = true;
            }

            if (status.AdcMask != 0 && existing.AdcMask != status.AdcMask)
            {
                existing.AdcMask = status.AdcMask;
                changed = true;
            }

            var normalizedTarget = string.IsNullOrWhiteSpace(status.BoardTarget) ? string.Empty : FirmwareTargetCatalog.NormalizeTarget(status.BoardTarget);
            if (!string.IsNullOrWhiteSpace(normalizedTarget) && !string.Equals(existing.BoardTarget, normalizedTarget, StringComparison.OrdinalIgnoreCase))
            {
                existing.BoardTarget = normalizedTarget;
                changed = true;
            }

            if (!string.IsNullOrWhiteSpace(status.FirmwareVersion) && !string.Equals(existing.FirmwareVersion, status.FirmwareVersion, StringComparison.Ordinal))
            {
                existing.FirmwareVersion = status.FirmwareVersion!;
                changed = true;
            }

            if (status.ReportHz > 0 && existing.ReportHz != status.ReportHz)
            {
                existing.ReportHz = status.ReportHz;
                changed = true;
            }

            changed |= UpdateKnownDeviceHardwarePins(existing, status);

            if (!string.Equals(existing.CalibrationState, device.CalibrationState, StringComparison.OrdinalIgnoreCase))
            {
                existing.CalibrationState = device.CalibrationState;
                changed = true;
            }

            if (!string.Equals(existing.LastSeenTransport, device.LastSeenTransport, StringComparison.OrdinalIgnoreCase))
            {
                existing.LastSeenTransport = device.LastSeenTransport;
                changed = true;
            }
        }

        device.StaIp = normalizedStaIp;
        if (!string.IsNullOrWhiteSpace(status.Role))
        {
            device.Role = status.Role!;
        }
        if (!string.IsNullOrWhiteSpace(status.BoardTarget))
        {
            device.BoardTarget = FirmwareTargetCatalog.Get(status.BoardTarget).Label;
        }
        if (!string.IsNullOrWhiteSpace(status.FirmwareVersion))
        {
            device.FirmwareVersion = status.FirmwareVersion!;
        }
        if (status.ReportHz > 0)
        {
            device.ReportHz = status.ReportHz;
        }
        device.ThumbPin = status.ThumbPin;
        device.IndexPin = status.IndexPin;
        device.MiddlePin = status.MiddlePin;
        device.RingPin = status.RingPin;
        device.PinkyPin = status.PinkyPin;
        device.JoystickVrxPin = status.JoystickVrxPin;
        device.JoystickVryPin = status.JoystickVryPin;
        device.JoystickSwPin = status.JoystickSwPin;
        device.FingerModuleCount = CountFingerModules(device.ThumbPin, device.IndexPin, device.MiddlePin, device.RingPin, device.PinkyPin);
        device.FingerModuleSummary = device.FingerModuleCount > 0 ? $"{device.FingerModuleCount} 个可用手指模块" : "模块数未知";
        device.BatteryAvailable = status.BatteryAvailable;
        device.BatteryPercent = status.BatteryPercent;
        device.BatteryMillivolts = status.BatteryMillivolts;
        device.ChipTempC = status.ChipTempC;
        device.BatteryChargingKnown = status.BatteryChargingKnown;
        device.BatteryCharging = status.BatteryCharging;
        device.BatterySummary = BuildBatterySummary(device.BatteryAvailable, device.BatteryPercent, device.BatteryChargingKnown, device.BatteryCharging);
        device.BatteryVoltageText = BuildBatteryVoltageText(device.BatteryAvailable, device.BatteryMillivolts);
        device.JoystickConnectionText = BuildDeviceJoystickSummary(new DiscoveryDevice
        {
            Role = device.Role,
            JoystickVrxPin = device.JoystickVrxPin,
            JoystickVryPin = device.JoystickVryPin,
            JoystickSwPin = device.JoystickSwPin
        });

        if (changed)
        {
            _configStore.Save(_config);
        }
    }

    private static bool UpdateKnownDeviceHardwarePins(KnownDevice device, SerialStatusDto status)
    {
        var changed = false;

        if (status.ThumbPin >= 0 && device.ThumbPin != status.ThumbPin)
        {
            device.ThumbPin = status.ThumbPin;
            changed = true;
        }
        if (status.IndexPin >= 0 && device.IndexPin != status.IndexPin)
        {
            device.IndexPin = status.IndexPin;
            changed = true;
        }
        if (status.MiddlePin >= 0 && device.MiddlePin != status.MiddlePin)
        {
            device.MiddlePin = status.MiddlePin;
            changed = true;
        }
        if (status.RingPin >= 0 && device.RingPin != status.RingPin)
        {
            device.RingPin = status.RingPin;
            changed = true;
        }
        if (status.PinkyPin >= 0 && device.PinkyPin != status.PinkyPin)
        {
            device.PinkyPin = status.PinkyPin;
            changed = true;
        }
        if (status.JoystickVrxPin >= 0 && device.JoystickVrxPin != status.JoystickVrxPin)
        {
            device.JoystickVrxPin = status.JoystickVrxPin;
            changed = true;
        }
        if (status.JoystickVryPin >= 0 && device.JoystickVryPin != status.JoystickVryPin)
        {
            device.JoystickVryPin = status.JoystickVryPin;
            changed = true;
        }
        if (status.JoystickSwPin >= 0 && device.JoystickSwPin != status.JoystickSwPin)
        {
            device.JoystickSwPin = status.JoystickSwPin;
            changed = true;
        }

        return changed;
    }

    private bool PersistDeviceRole(DeviceVm device, string role)
    {
        var normalizedRole = NormalizeRoleForUi(role, device.Role);
        var changed = false;
        var existing = FindKnownDevice(device.Mac, device.DisplayName, device.SerialPort, device.StaIp);

        if (existing is null)
        {
            existing = new KnownDevice
            {
                Name = device.DisplayName,
                Mac = device.Mac,
                SerialPort = device.SerialPort,
                StaIp = device.StaIp,
                PreferredRole = normalizedRole,
                SavedRole = normalizedRole,
                UdpPort = device.UdpPort,
                AdcMask = device.AdcMask,
                BoardTarget = ResolveFirmwareTargetForDevice(device),
                FirmwareVersion = device.FirmwareVersion,
                ReportHz = device.ReportHz,
                ThumbPin = device.ThumbPin,
                IndexPin = device.IndexPin,
                MiddlePin = device.MiddlePin,
                RingPin = device.RingPin,
                PinkyPin = device.PinkyPin,
                JoystickVrxPin = device.JoystickVrxPin,
                JoystickVryPin = device.JoystickVryPin,
                JoystickSwPin = device.JoystickSwPin,
                CalibrationState = device.CalibrationState,
                LastSeenTransport = device.LastSeenTransport
            };
            _config.Devices.Add(existing);
            changed = true;
        }
        else
        {
            if (!string.Equals(existing.PreferredRole, normalizedRole, StringComparison.OrdinalIgnoreCase))
            {
                existing.PreferredRole = normalizedRole;
                changed = true;
            }

            if (!string.Equals(existing.SavedRole, normalizedRole, StringComparison.OrdinalIgnoreCase))
            {
                existing.SavedRole = normalizedRole;
                changed = true;
            }
        }

        if (changed)
        {
            _configStore.Save(_config);
        }

        return changed;
    }

    private void SaveKnownDevice(DeviceVm device, string configuredHostIp, int udpPort, int adcMask, string role)
    {
        var existing = FindKnownDevice(device.Mac, device.DisplayName, device.SerialPort, device.StaIp);
        if (existing is null)
        {
            existing = new KnownDevice();
            _config.Devices.Add(existing);
        }

        existing.Name = device.DisplayName;
        existing.Mac = device.Mac;
        existing.BleAddress = string.Empty;
        existing.SerialPort = device.SerialPort;
        existing.StaIp = PreferStaIp(device.StaIp, existing.StaIp);
        existing.PreferredRole = role;
        existing.SavedRole = role;
        existing.UdpPort = udpPort;
        existing.AdcMask = adcMask;
        existing.BoardTarget = ResolveFirmwareTargetForDevice(device);
        existing.FirmwareVersion = device.FirmwareVersion;
        existing.ReportHz = device.ReportHz > 0 ? device.ReportHz : _config.Firmware.ReportRateHz;
        existing.ThumbPin = device.ThumbPin;
        existing.IndexPin = device.IndexPin;
        existing.MiddlePin = device.MiddlePin;
        existing.RingPin = device.RingPin;
        existing.PinkyPin = device.PinkyPin;
        existing.JoystickVrxPin = device.JoystickVrxPin;
        existing.JoystickVryPin = device.JoystickVryPin;
        existing.JoystickSwPin = device.JoystickSwPin;
        existing.CalibrationState = device.CalibrationState;
        existing.LastSeenTransport = device.LastSeenTransport;
        _config.Runtime.HostIp = string.IsNullOrWhiteSpace(configuredHostIp)
            || string.Equals(configuredHostIp, "auto", StringComparison.OrdinalIgnoreCase)
            ? "auto"
            : OpenFingerWire.IsLocalHostIp(configuredHostIp) && !OpenFingerWire.IsDeprioritizedLocalIp(configuredHostIp)
                ? configuredHostIp
                : "auto";
        _config.Runtime.DeviceUdpPort = udpPort;
        _configStore.Save(_config);
        SyncUdpMonitorMode();
        _lastProcessStatusRefreshUtc = DateTime.UtcNow;
        _lastPortInventoryRefreshUtc = DateTime.MinValue;
    }

    /// <summary>
    /// 从刷写工具的原始输出里挑出真正有用的错误行（espflash 的 "Error:" / "×" 那几行），
    /// 避免把整段几百行的重试日志都塞进过程记录。
    /// </summary>
    private static string ExtractFlashFailureDetail(string? rawOutput)
    {
        if (string.IsNullOrWhiteSpace(rawOutput))
        {
            return string.Empty;
        }

        var lines = rawOutput
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToList();

        var interesting = lines
            .Where(line => line.StartsWith("Error", StringComparison.OrdinalIgnoreCase)
                        || line.StartsWith("×", StringComparison.Ordinal)
                        || line.Contains("os error", StringComparison.OrdinalIgnoreCase)
                        || line.Contains("serial_not_found", StringComparison.OrdinalIgnoreCase)
                        || line.Contains("Failed to connect", StringComparison.OrdinalIgnoreCase)
                        || line.Contains("Permission denied", StringComparison.OrdinalIgnoreCase)
                        || line.Contains("Access is denied", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.Ordinal)
            .Take(4)
            .ToList();

        // 一条都没匹配到就退回最后一行，至少别显示空白
        if (interesting.Count == 0)
        {
            interesting.Add(lines[^1]);
        }

        return string.Join(" | ", interesting);
    }

    private string FormatFirmwareFailure(string operationName, Exception ex)
    {
        var output = _vm.FirmwareOutput ?? string.Empty;
        if (ex.Message.Contains("ROM 下载模式", StringComparison.OrdinalIgnoreCase))
        {
            return $"{operationName}失败: {ex.Message}";
        }

        if (output.Contains("could not find espflash.exe", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("could not find espflash.exe", StringComparison.OrdinalIgnoreCase))
        {
            return $"{operationName}失败: 本机缺少 espflash 刷写组件。请重新打开 OpenFinger.Control 后再试；如果还是失败，再告诉我。";
        }

        if (output.Contains("Failed to connect", StringComparison.OrdinalIgnoreCase)
            || output.Contains("could not connect to device", StringComparison.OrdinalIgnoreCase)
            || output.Contains("No serial data received", StringComparison.OrdinalIgnoreCase))
        {
            return $"{operationName}失败: 芯片没有进入下载模式，或者进入下载模式后串口号变了。请按住 BOOT，点一下 RESET，松开 BOOT，然后重新刷写。";
        }

        if (output.Contains("manifest referenced missing firmware files", StringComparison.OrdinalIgnoreCase))
        {
            return $"{operationName}失败: 固件包不完整，缺少必要的二进制文件。";
        }

        if (output.Contains("device did not answer OFSTATUS", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("device did not answer OFSTATUS", StringComparison.OrdinalIgnoreCase))
        {
            return $"{operationName}：固件已写入成功，但重启后没有读回设备状态。最可能的原因是刷写会清空设备保存的 Wi-Fi 配置，设备因此暂时离线；这不是固件写入失败，重新配网（或在设备页写入 Wi-Fi）让设备恢复在线即可。";
        }

        if (output.Contains("Could not find file", StringComparison.OrdinalIgnoreCase)
            || output.Contains("The device attached to the system is not functioning", StringComparison.OrdinalIgnoreCase))
        {
            return $"{operationName}失败: 当前串口已经断开、重启或变号了。请重新插拔设备，刷新串口后再试。";
        }

        if (output.Contains("Access to the path", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("Access to the path", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("denied", StringComparison.OrdinalIgnoreCase))
        {
            return $"{operationName}失败: 设备刚刷完时串口还在被系统重新接管，或者串口号已经变了。我已经加了自动等待和重试；如果这次仍失败，刷新串口后再试一次。";
        }

        return $"{operationName}失败: {ex.Message}";
    }
}
