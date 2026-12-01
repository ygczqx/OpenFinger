namespace OpenFinger.Control;

public partial class GestureCalibrationDialog : Window
{
    private readonly TaskCompletionSource<bool> _startSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
    // 每次重试都要换一个新的信号源：单个 TaskCompletionSource 一旦完成就永远返回 true，
    // 会导致"点一次重新校准后无限重试下去"。
    private TaskCompletionSource<bool> _retrySource = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public GestureCalibrationDialog(string handLabel, string comboLabel)
    {
        InitializeComponent();
        TitleTextBlock.Text = $"{handLabel} {comboLabel}";
        SubtitleTextBlock.Text = "先记录自然张开，再连续完成 5 次「捏合 → 完全张开」。\n每次回到张开位置会自动计数，系统据此生成更稳的触发和释放阈值。";
        ShowReady();
    }

    public bool IsCancellationRequested { get; private set; }

    public Task<bool> WaitForStartAsync() => _startSource.Task;

    private void OnStartClick(object sender, RoutedEventArgs e)
    {
        StartButton.IsEnabled = false;
        _startSource.TrySetResult(true);
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        IsCancellationRequested = true;
        _retrySource.TrySetResult(false);
        if (!_startSource.Task.IsCompleted)
        {
            _startSource.TrySetResult(false);
        }

        Close();
    }

    public void ShowReady()
    {
        StepTextBlock.Text = "准备开始";
        HintTextBlock.Text = "点开始后，先保持自然张开，再连续完成 5 次「捏合 → 完全张开」。\n系统按回到张开位置的动作自动计数。";
        LiveTextBlock.Text = "校准前请先确认当前手已经在实时输入。";
        SamplingProgressBar.Maximum = 1;
        SamplingProgressBar.Value = 0;
    }

    public void ShowSampling(string step, int durationMs)
    {
        StepTextBlock.Text = step;
        HintTextBlock.Text = "保持动作稳定，系统会自动采样。";
        LiveTextBlock.Text = "正在等待实时数据...";
        SamplingProgressBar.Maximum = Math.Max(1, durationMs);
        SamplingProgressBar.Value = 0;
        StartButton.IsEnabled = false;
        CancelButton.Content = "终止";
    }

    public void UpdateSamplingProgress(int remainingMs, bool available)
    {
        SamplingProgressBar.Value = SamplingProgressBar.Maximum - remainingMs;
        LiveTextBlock.Text = available
            ? "正在记录张开基线..."
            : "当前没有拿到稳定输入，请保持设备在线。";
    }

    /// <summary>事件驱动采样：进度按已完成的捏合次数走，不再是时间条。</summary>
    public void ShowRepeatTracking(string comboLabel, int totalRepeats, int completed)
    {
        HintTextBlock.Text = $"把 {comboLabel} 捏到底，然后完全张开。\n每一次回到张开位置都会自动计数，最多 3 秒一次。";
        SamplingProgressBar.Maximum = Math.Max(1, totalRepeats);
        SamplingProgressBar.Value = completed;
        StepTextBlock.Text = $"捏合采样 {completed} / {totalRepeats}";
        StartButton.IsEnabled = false;
        CancelButton.Content = "终止";
    }

    public void UpdateRepeatTracking(int completed, int totalRepeats, string phase, double deviation, bool available)
    {
        StepTextBlock.Text = $"捏合采样 {completed} / {totalRepeats}";
        SamplingProgressBar.Maximum = Math.Max(1, totalRepeats);
        SamplingProgressBar.Value = completed;
        LiveTextBlock.Text = available
            ? $"{phase} · 相对张开基线的偏离 {deviation:0.00}"
            : "当前没有拿到稳定输入，请保持设备在线。";
    }

    public void ShowFailure(string message)
    {
        StepTextBlock.Text = "校准失败";
        HintTextBlock.Text = message;
        LiveTextBlock.Text = "点「重新校准」再试一次，或者关闭窗口。";
        StartButton.Visibility = Visibility.Collapsed;
        RetryButton.Visibility = Visibility.Visible;
        CancelButton.Content = "关闭";
    }

    /// <summary>失败后等待用户选择：true = 重新校准，false = 关闭/取消。</summary>
    public Task<bool> WaitForRetryAsync() => _retrySource.Task;

    private void OnRetryClick(object sender, RoutedEventArgs e)
    {
        RetryButton.Visibility = Visibility.Collapsed;
        RetryButton.IsEnabled = false;
        _retrySource.TrySetResult(true);
    }

    /// <summary>用户点了重新校准：把界面恢复成"采样中"的初始状态。</summary>
    public void BeginRetry()
    {
        // 重要：换一个新的重试信号，避免上一轮的 true 让下一轮立即又"重试"
        _retrySource = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        StepTextBlock.Text = "重新开始";
        HintTextBlock.Text = "先保持自然张开，再连续完成 5 次「捏合 → 完全张开」。";
        LiveTextBlock.Text = "正在等待实时数据...";
        SamplingProgressBar.Maximum = 1;
        SamplingProgressBar.Value = 0;
        StartButton.Visibility = Visibility.Collapsed;
        RetryButton.Visibility = Visibility.Collapsed;
        CancelButton.Content = "终止";
    }

    public void ShowSuccess(string message)
    {
        StepTextBlock.Text = "校准完成";
        HintTextBlock.Text = message;
        LiveTextBlock.Text = "关闭窗口后，这个组合就会按新阈值参与识别。";
        StartButton.Visibility = Visibility.Collapsed;
        CancelButton.Content = "完成";
    }
}
