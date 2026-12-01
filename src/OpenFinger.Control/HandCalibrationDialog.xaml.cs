using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace OpenFinger.Control;

public partial class HandCalibrationDialog : Window
{
    private const int PrepareSeconds = 3;

    // 每个姿势的采样参数（逐指模式与快速模式共用）。
    private const int SampleCount = 15;
    private const int SampleIntervalMs = 40;

    // 快速模式判为"该指没有真正变化"的最小 ADC 差值。低于它就不覆盖原有校准，
    // 避免用几乎相等的伸直/弯曲值算出乱跳的弯曲度。
    private // 有效性阈值已取消：只要采到伸直/弯曲两个值就保存（差值为 0 也接受）。
    const int QuickMinDeltaRaw = 0;

    public sealed class CalibrationResult
    {
        public string FingerName { get; init; } = string.Empty;
        public int OpenRaw { get; init; } = -1;
        public int ClosedRaw { get; init; } = -1;
    }

    private sealed class CalibrationEntry : ObservableObject
    {
        private string _displayName = string.Empty;
        private string _name = string.Empty;
        private int _openRaw = -1;
        private int _closedRaw = -1;
        private string _summary = "等待开始";
        private string _detail = "还没有开始记录";

        public string DisplayName { get => _displayName; set => SetProperty(ref _displayName, value); }
        public string Name { get => _name; set => SetProperty(ref _name, value); }
        public int OpenRaw
        {
            get => _openRaw;
            set
            {
                if (SetProperty(ref _openRaw, value))
                {
                    Raise(nameof(OpenRawText));
                }
            }
        }

        public int ClosedRaw
        {
            get => _closedRaw;
            set
            {
                if (SetProperty(ref _closedRaw, value))
                {
                    Raise(nameof(ClosedRawText));
                }
            }
        }

        public string Summary { get => _summary; set => SetProperty(ref _summary, value); }
        public string Detail { get => _detail; set => SetProperty(ref _detail, value); }
        public string OpenRawText => OpenRaw >= 0 ? $"伸直 {OpenRaw}" : "伸直 --";
        public string ClosedRawText => ClosedRaw >= 0 ? $"弯曲 {ClosedRaw}" : "弯曲 --";
    }

    private readonly ObservableCollection<FingerRuntimeVm> _fingers;
    private readonly ObservableCollection<CalibrationEntry> _entries = new();
    private readonly List<CalibrationResult> _results = new();
    private CancellationTokenSource? _runCts;
    private bool _quickMode = true;

    public IReadOnlyList<CalibrationResult> Results => _results;

    public HandCalibrationDialog(string side, ObservableCollection<FingerRuntimeVm> fingers, HandConfig handConfig)
    {
        InitializeComponent();
        _fingers = fingers;

        // 窗口按内容需要的尺寸设计（约 760x780），但必须夹在屏幕工作区内，
        // 否则在 768/900 高度的屏幕上底部按钮会被切掉。
        FitToWorkArea();

        foreach (var pair in handConfig.Fingers.Where(item =>
                     item.Value.Enabled
                     && fingers.Any(finger => string.Equals(finger.Name, item.Key, StringComparison.OrdinalIgnoreCase) && finger.Active)))
        {
            _entries.Add(new CalibrationEntry
            {
                Name = pair.Key,
                DisplayName = GetFingerDisplayName(pair.Key)
            });
        }

        ResultItemsControl.ItemsSource = _entries;
        TitleText.Text = side == "left" ? "左手校准" : "右手校准";
        SubtitleText.Text = $"按提示完成{(side == "left" ? "左手" : "右手")}每根启用手指的伸直和弯曲记录。";
        ApplyProMode(false);

        if (_entries.Count == 0)
        {
            StepText.Text = "没有可校准的手指";
            InstructionText.Text = "当前这只手还没有检测到可用于校准的手指输入。";
            FriendlyHintText.Text = "请先确认设备已经连接，并且手指实时输入能正常变化。";
            StartButton.IsEnabled = false;
            QuickModeToggle.IsEnabled = false;
        }

        // 默认走快速模式（五指同时记录，2 步）。赋值会触发 OnQuickModeChanged，
        // 从而把界面文案切到对应模式。
        QuickModeToggle.IsChecked = true;
        UpdateModeDescription();
    }

    private void FitToWorkArea()
    {
        var work = SystemParameters.WorkArea;
        var maxWidth = Math.Max(MinWidth, work.Width - 40);
        var maxHeight = Math.Max(MinHeight, work.Height - 40);
        MaxWidth = maxWidth;
        MaxHeight = maxHeight;

        if (double.IsNaN(Width) || Width > maxWidth)
        {
            Width = maxWidth;
        }

        if (double.IsNaN(Height) || Height > maxHeight)
        {
            Height = maxHeight;
        }
    }

    private void OnQuickModeChanged(object sender, RoutedEventArgs e)
    {
        _quickMode = QuickModeToggle.IsChecked == true;
        UpdateModeDescription();
    }

    private void UpdateModeDescription()
    {
        if (_entries.Count == 0)
        {
            return;
        }

        SubtitleText.Text = _quickMode
            ? "快速模式：整只手只摆两个姿势，五指同时记录。"
            : "逐指模式：按提示依次完成每根手指的伸直和弯曲记录。";
        StepText.Text = _quickMode ? "准备开始 · 快速模式（2 步）" : "准备开始 · 逐指模式";
        InstructionText.Text = _quickMode
            ? "点击开始后：先把五指全部自然伸直，再一起慢慢弯到最用力。"
            : "点击开始后，系统会依次提示你先伸直、再弯曲每根手指。";
        FriendlyHintText.Text = _quickMode
            ? "两个姿势各保持一小会儿，五根手指会同时取样并取中位数。"
            : "保持动作稳定一小会儿就可以，系统会自动取较稳的结果。";
    }

    private void StartButton_Click(object sender, RoutedEventArgs e)
    {
        StartButton.IsEnabled = false;
        _runCts = new CancellationTokenSource();
        _ = RunCalibrationAsync(_runCts.Token);
    }

    private async Task RunCalibrationAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (_quickMode)
            {
                await RunQuickCalibrationAsync(cancellationToken);
                return;
            }

            for (var index = 0; index < _entries.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var entry = _entries[index];
                var fingerVm = _fingers.FirstOrDefault(item => string.Equals(item.Name, entry.Name, StringComparison.OrdinalIgnoreCase));
                if (fingerVm is null)
                {
                    entry.Summary = "未检测到输入";
                    entry.Detail = "没有找到这根手指的实时数据。";
                    continue;
                }

                await RunSingleStepAsync(entry, fingerVm, isOpenStep: true, cancellationToken);
                await RunSingleStepAsync(entry, fingerVm, isOpenStep: false, cancellationToken);
                entry.Summary = "已完成";
                entry.Detail = "伸直值和弯曲值都已记录。";
            }

            StepText.Text = "校准完成";
            InstructionText.Text = "这只手的所有启用手指都已经记录完成。";
            FriendlyHintText.Text = "结果会自动保存并立刻生效。";
            FooterText.Text = "校准完成，正在保存。";
            BuildCalibrationResults(0);
            await Task.Delay(500, cancellationToken);
            DialogResult = true;
            Close();
        }
        catch (OperationCanceledException)
        {
            FooterText.Text = "校准已取消。";
        }
    }

    /// <summary>
    /// 快速模式：不再逐指各来一遍，而是让整只手只摆两个姿势——
    /// 五指同时自然伸直、五指同时弯到最用力——每个姿势同时对五根手指采样取中位数。
    /// 步骤从 10 步（5 指 × 2 姿势）降到 2 步。
    /// </summary>
    private async Task RunQuickCalibrationAsync(CancellationToken cancellationToken)
    {
        var openPose = await RunQuickPoseStepAsync(isOpenStep: true, cancellationToken);
        var closedPose = await RunQuickPoseStepAsync(isOpenStep: false, cancellationToken);

        var weakFingers = new List<string>();
        foreach (var entry in _entries)
        {
            var (openMedian, openRange) = openPose.TryGetValue(entry.Name, out var open) ? open : (-1, 0);
            var (closedMedian, closedRange) = closedPose.TryGetValue(entry.Name, out var closed) ? closed : (-1, 0);

            entry.OpenRaw = openMedian;
            entry.ClosedRaw = closedMedian;

            if (openMedian < 0 || closedMedian < 0)
            {
                entry.Summary = "记录失败";
                entry.Detail = "没有采到有效数据，请确认这根手指有实时输入。";
                continue;
            }

            var delta = Math.Abs(closedMedian - openMedian);
            if (delta < QuickMinDeltaRaw)
            {
                weakFingers.Add(entry.DisplayName);
                entry.Summary = "变化过小，已跳过";
                entry.Detail = $"伸直 {openMedian}（波动 {openRange}）/ 弯曲 {closedMedian}（波动 {closedRange}），差值只有 {delta}，保留原有校准。";
            }
            else
            {
                entry.Summary = "已完成";
                entry.Detail = $"伸直 {openMedian}（波动 {openRange}）/ 弯曲 {closedMedian}（波动 {closedRange}），差值 {delta}。";
            }
        }

        StepText.Text = "快速校准完成";
        InstructionText.Text = "五指同时记录完成，结果会自动保存并立刻生效。";
        FriendlyHintText.Text = weakFingers.Count == 0
            ? "五根手指的伸直/弯曲差值都正常。"
            : $"{string.Join("、", weakFingers)} 的变化过小，已保留原校准；建议检查该路传感器接线，或用逐指模式复核。";
        FooterText.Text = "快速校准完成，正在保存。";

        BuildCalibrationResults(_quickMode ? QuickMinDeltaRaw : 0);
        if (_results.Count == 0)
        {
            // 一个有效结果都没有时不要关闭窗口，更不能让调用方以为校准成功。
            StepText.Text = "没有记录到有效变化";
            InstructionText.Text = "五根手指在两个姿势之间的差值都太小，可能是姿势没有真正变化，或者该路传感器没有接好。";
            FriendlyHintText.Text = "请重新摆好两个姿势再点一次开始；也可以关掉本窗口，改用逐指模式逐根复核。";
            FooterText.Text = "本次没有保存任何校准，原有校准保持不变。";
            StartButton.IsEnabled = true;
            return;
        }

        await Task.Delay(500, cancellationToken);
        DialogResult = true;
        Close();
    }

    private async Task<Dictionary<string, (int Median, int Range)>> RunQuickPoseStepAsync(
        bool isOpenStep,
        CancellationToken cancellationToken)
    {
        var poseName = isOpenStep ? "五指同时伸直" : "五指同时弯曲";
        StepText.Text = isOpenStep ? "第 1/2 步 · 五指同时伸直" : "第 2/2 步 · 五指同时弯曲";
        InstructionText.Text = isOpenStep
            ? "请让这只手的五指全部自然伸直并保持不动，倒计时结束后会同时记录五根手指。"
            : "请让这只手的五指一起慢慢弯到最用力的位置并保持不动，倒计时结束后会同时记录。";
        FriendlyHintText.Text = isOpenStep
            ? "不用刻意绷紧，整只手保持自然稳定即可。"
            : "保持这个姿势一小会儿，五根手指会一起取较稳的结果。";

        // 倒计时期间实时显示每根手指当前读数，方便确认五路输入都在工作。
        for (var remain = PrepareSeconds; remain >= 1; remain--)
        {
            cancellationToken.ThrowIfCancellationRequested();
            UpdateLiveReadouts();
            FooterText.Text = $"{poseName}：{remain} 秒后开始记录。";
            await Task.Delay(1000, cancellationToken);
        }

        FooterText.Text = "正在同时记录五指…";
        var samples = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in _entries)
        {
            samples[entry.Name] = new List<int>();
        }

        for (var index = 0; index < SampleCount; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Delay(SampleIntervalMs, cancellationToken);
            foreach (var entry in _entries)
            {
                var fingerVm = FindFinger(entry.Name);
                if (fingerVm is not null && fingerVm.Raw >= 0)
                {
                    samples[entry.Name].Add(fingerVm.Raw);
                }
            }

            UpdateLiveReadouts();
        }

        var pose = new Dictionary<string, (int Median, int Range)>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in _entries)
        {
            pose[entry.Name] = ComputeMedianAndRange(samples[entry.Name]);
        }

        return pose;
    }

    private void UpdateLiveReadouts()
    {
        foreach (var entry in _entries)
        {
            var fingerVm = FindFinger(entry.Name);
            if (fingerVm is null)
            {
                continue;
            }

            entry.Detail = fingerVm.Raw >= 0 ? $"当前读数 {fingerVm.Raw}" : "等待实时数据…";
        }
    }

    private FingerRuntimeVm? FindFinger(string fingerName)
    {
        return _fingers.FirstOrDefault(item => string.Equals(item.Name, fingerName, StringComparison.OrdinalIgnoreCase));
    }

    private static (int Median, int Range) ComputeMedianAndRange(List<int> samples)
    {
        if (samples.Count == 0)
        {
            return (-1, 0);
        }

        samples.Sort();
        return (samples[samples.Count / 2], samples[^1] - samples[0]);
    }

    private async Task RunSingleStepAsync(
        CalibrationEntry entry,
        FingerRuntimeVm fingerVm,
        bool isOpenStep,
        CancellationToken cancellationToken)
    {
        var actionText = isOpenStep ? "自然伸直并保持不动" : "慢慢弯到最用力的位置并保持不动";
        StepText.Text = $"{entry.DisplayName} · {(isOpenStep ? "伸直记录" : "弯曲记录")}";
        InstructionText.Text = $"请让{entry.DisplayName}{actionText}，倒计时结束后系统会自动记录。";
        FriendlyHintText.Text = isOpenStep
            ? "不用刻意绷紧，保持自然稳定就可以。"
            : "保持这个姿势一小会儿，系统会自动取较稳的结果。";

        for (var remain = PrepareSeconds; remain >= 1; remain--)
        {
            cancellationToken.ThrowIfCancellationRequested();
            FooterText.Text = $"{entry.DisplayName}：{remain} 秒后开始记录。";
            await Task.Delay(1000, cancellationToken);
        }

        FooterText.Text = $"正在记录 {entry.DisplayName}…";
        var (median, range) = await SampleFingerRawAsync(fingerVm, cancellationToken);
        if (isOpenStep)
        {
            entry.OpenRaw = median;
            entry.Summary = "已记录伸直，接下来请弯曲";
            entry.Detail = median >= 0 ? $"伸直值 {median}，采样波动 {range}" : "伸直记录失败，没有采到有效数据。";
            FooterText.Text = median >= 0
                ? $"{entry.DisplayName} 的伸直姿势已记录。"
                : $"{entry.DisplayName} 的伸直姿势没有记录成功。";
        }
        else
        {
            entry.ClosedRaw = median;
            entry.Summary = median >= 0 ? "已记录弯曲" : "弯曲记录失败";
            entry.Detail = median >= 0 ? $"弯曲值 {median}，采样波动 {range}" : "弯曲记录失败，没有采到有效数据。";
            FooterText.Text = median >= 0
                ? $"{entry.DisplayName} 的弯曲姿势已记录。"
                : $"{entry.DisplayName} 的弯曲姿势没有记录成功。";
        }

        await Task.Delay(500, cancellationToken);
    }

    private void OnAdvancedModeChanged(object sender, RoutedEventArgs e)
    {
        ApplyProMode(AdvancedModeToggle.IsChecked == true);
    }

    private void ApplyProMode(bool enabled)
    {
        // Advanced mode now only reveals detailed values inside the result list.
    }

    private void BuildCalibrationResults(int minimumDeltaRaw)
    {
        _results.Clear();
        foreach (var entry in _entries)
        {
            // minimumDeltaRaw 为 0 时等价于原来的 "伸直 == 弯曲 就丢弃"；
            // 快速模式传入 QuickMinDeltaRaw，把差值过小的手指排除在外（保留其原有校准）。
            if (entry.OpenRaw < 0
                || entry.ClosedRaw < 0
                || entry.OpenRaw == entry.ClosedRaw
                || Math.Abs(entry.ClosedRaw - entry.OpenRaw) < minimumDeltaRaw)
            {
                continue;
            }

            _results.Add(new CalibrationResult
            {
                FingerName = entry.Name,
                OpenRaw = entry.OpenRaw,
                ClosedRaw = entry.ClosedRaw
            });
        }
    }

    private static async Task<(int Median, int Range)> SampleFingerRawAsync(FingerRuntimeVm finger, CancellationToken cancellationToken)
    {
        var samples = new List<int>();
        for (var i = 0; i < SampleCount; i++)
        {
            await Task.Delay(SampleIntervalMs, cancellationToken);
            if (finger.Raw >= 0)
            {
                samples.Add(finger.Raw);
            }
        }

        return ComputeMedianAndRange(samples);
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

    protected override void OnClosed(EventArgs e)
    {
        _runCts?.Cancel();
        _runCts?.Dispose();
        base.OnClosed(e);
    }
}
