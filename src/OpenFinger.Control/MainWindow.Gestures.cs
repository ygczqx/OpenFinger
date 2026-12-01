using System.Diagnostics;

namespace OpenFinger.Control;

public partial class MainWindow
{
    private const int GestureCalibrationRepeatCount = 5;
    private const int GestureCalibrationMinimumValidRepeats = 3;
    private const int GestureCalibrationOpenDurationMs = 1500;
    private const int GestureCalibrationPollMs = 45;

    // 事件驱动的捏合采样：一次「明显偏离张开基线 → 回到基线」记一次，不按固定时间窗切。
    private const double GesturePinchEnterFloor = 0.08;
    private const double GesturePinchEnterSigmaScale = 3.0;
    private const double GesturePinchExitFloor = 0.04;
    private const double GesturePinchExitSigmaScale = 1.5;
    private const double GesturePinchPlateauRatio = 0.60;
    private const int GesturePinchEnterFrames = 2;
    private const int GesturePinchExitFrames = 3;
    private const int GesturePinchMinPlateauFrames = 5;
    private static readonly TimeSpan GestureCalibrationRepeatLimit = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan GestureCalibrationRoundLimit = TimeSpan.FromSeconds(20);
    private const double GestureCompetitionMargin = 0.035;
    private const double GestureRiseAlpha = 0.42;
    private const double GestureFallAlpha = 0.24;

    // 触发判定一律使用未平滑的原始分数，平滑只用于界面显示。
    // 之前用平滑值过阈值，从捏合到按键会多出 2~4 帧（约 70~130 ms）的爬坡延迟。
    private static readonly TimeSpan GestureDebounceWindow = TimeSpan.FromMilliseconds(35);
    private static readonly TimeSpan GestureMinHoldWindow = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan GestureCooldownWindow = TimeSpan.FromMilliseconds(70);

    private sealed class GestureRuntimeLatchState
    {
        public double Score { get; set; }
        public double RawScore { get; set; }
        public double PrimaryScore { get; set; }
        public double SupportScore { get; set; }
        public double StabilityScore { get; set; }
        public bool Active { get; set; }
        public DateTime AboveTriggerSinceUtc { get; set; } = DateTime.MinValue;
        public DateTime ActivatedUtc { get; set; } = DateTime.MinValue;
        public DateTime ReleasedUtc { get; set; } = DateTime.MinValue;
    }

    private sealed class GestureButtonPublishState
    {
        public bool TriggerClick { get; set; }
        public bool GripClick { get; set; }
        public bool PrimaryClick { get; set; }
        public bool SecondaryClick { get; set; }
        public bool SystemClick { get; set; }
    }

    private sealed class GestureBendObservation
    {
        public required double[] Bends { get; init; }
    }

    private sealed class GestureRepeatAggregate
    {
        public required double ThumbMedian { get; init; }
        public required double TargetMedian { get; init; }
        public required double[] SupportMedians { get; init; }
        public double PrimaryScore { get; init; }
    }

    private sealed class GestureEvaluationMetrics
    {
        public double PrimaryScore { get; init; }
        public double SupportScore { get; init; }
        public double StabilityScore { get; init; }
        public double ConfidenceScore { get; init; }
    }

    /// <summary>事件驱动采样用的张开基线参照。</summary>
    private sealed class GesturePinchReference
    {
        public required double[] OpenBends { get; init; }
        public required double EnterThreshold { get; init; }
        public required double ExitThreshold { get; init; }
    }

    private readonly Dictionary<string, Dictionary<string, GestureRuntimeLatchState>> _gestureRuntimeStateBySide = CreateGestureRuntimeState();

    private static Dictionary<string, Dictionary<string, GestureRuntimeLatchState>> CreateGestureRuntimeState()
    {
        static Dictionary<string, GestureRuntimeLatchState> CreateComboMap()
        {
            return GestureComboCatalog.Definitions.ToDictionary(
                item => item.Key,
                _ => new GestureRuntimeLatchState(),
                StringComparer.OrdinalIgnoreCase);
        }

        return new Dictionary<string, Dictionary<string, GestureRuntimeLatchState>>(StringComparer.OrdinalIgnoreCase)
        {
            ["left"] = CreateComboMap(),
            ["right"] = CreateComboMap()
        };
    }

    public void SetGestureHandEnabled(string side, bool enabled)
    {
        var hand = GetGestureHandSettings(side);
        hand.Enabled = enabled;
        _configStore.Save(_config);
        PublishRuntimeFrame();
        RefreshUiFromState();
        SetPinnedStatusLine($"{(IsLeftSide(side) ? "左手" : "右手")}手势已{(enabled ? "启用" : "关闭")}。", 4);
    }

    public void SetGestureMappingEnabled(string side, string comboKey, bool enabled)
    {
        var binding = GetGestureBinding(side, comboKey);
        binding.Enabled = enabled;
        _configStore.Save(_config);
        PublishRuntimeFrame();
        RefreshUiFromState();
        SetPinnedStatusLine($"{(IsLeftSide(side) ? "左手" : "右手")}{GetGestureComboLabel(comboKey, binding)}已{(enabled ? "启用" : "关闭")}。", 4);
    }

    public void SetGestureMappedButton(string side, string comboKey, string mappedButton)
    {
        var binding = GetGestureBinding(side, comboKey);
        binding.MappedButton = GestureButtonCatalog.Normalize(mappedButton);
        binding.Enabled = !string.Equals(binding.MappedButton, GestureButtonCatalog.Disabled, StringComparison.OrdinalIgnoreCase);
        _configStore.Save(_config);
        PublishRuntimeFrame();
        RefreshUiFromState();
        SetPinnedStatusLine(
            $"{(IsLeftSide(side) ? "左手" : "右手")}{GetGestureComboLabel(comboKey, binding)}已映射到 {GestureButtonCatalog.GetLabel(side, binding.MappedButton)}。",
            4);
    }

    /// <summary>
    /// 设置某个组合的两根手指。组合槽位固定，但手指可以由用户自选（例如"小指 + 无名指"）。
    /// 改过手指后，旧校准不再适用，需要重新校准该组合。
    /// </summary>
    public void SetGestureFingerPair(string side, string comboKey, int fingerA, int fingerB)
    {
        if (fingerA == fingerB
            || !GestureComboCatalog.FingerOptions.Any(item => item.Value == fingerA)
            || !GestureComboCatalog.FingerOptions.Any(item => item.Value == fingerB))
        {
            SetPinnedStatusLine("捏合组合需要两根不同的手指。", 4);
            RefreshUiFromState();
            return;
        }

        var binding = GetGestureBinding(side, comboKey);
        if (binding.FingerA == fingerA && binding.FingerB == fingerB)
        {
            return;
        }

        binding.FingerA = fingerA;
        binding.FingerB = fingerB;
        _configStore.Save(_config);
        var needsCalibration = !IsGestureCalibrationValid(comboKey, binding, out _, out _);
        PublishRuntimeFrame();
        RefreshUiFromState();
        var handLabel = IsLeftSide(side) ? "左手" : "右手";
        var label = GestureComboCatalog.BuildPairLabel(fingerA, fingerB);
        SetPinnedStatusLine(
            needsCalibration
                ? $"{handLabel}{label}已更新，需要重新校准。"
                : $"{handLabel}{label}已更新。",
            4);
    }

    public async Task CalibrateGestureAsync(string side, string comboKey)
    {
        var currentBinding = GetGestureBinding(side, comboKey);
        var (fingerA, fingerB) = ResolveGestureFingers(comboKey, currentBinding);
        var pairLabel = GestureComboCatalog.BuildPairLabel(fingerA, fingerB);
        var handLabel = IsLeftSide(side) ? "左手" : "右手";
        var dialog = new GestureCalibrationDialog(handLabel, pairLabel)
        {
            Owner = this
        };
        dialog.Show();
        Activate();
        if (!await dialog.WaitForStartAsync())
        {
            SetPinnedStatusLine("已取消手势校准。", 3);
            return;
        }

        var attemptCount = 0;
        while (attemptCount < 20)
        {
            attemptCount++;
            var attempt = await RunGestureCalibrationAttemptAsync(
                dialog, side, comboKey, fingerA, fingerB, pairLabel, handLabel);

            if (attempt != GestureCalibrationAttempt.Failed)
            {
                return;
            }

            // 失败后等用户选：重新校准 / 关闭
            if (!await dialog.WaitForRetryAsync())
            {
                return;
            }

            dialog.BeginRetry();
            await Task.Delay(200);
        }
    }

    private enum GestureCalibrationAttempt
    {
        Success,
        Failed,
        Cancelled
    }

    private async Task<GestureCalibrationAttempt> RunGestureCalibrationAttemptAsync(
        GestureCalibrationDialog dialog,
        string side,
        string comboKey,
        int fingerA,
        int fingerB,
        string pairLabel,
        string handLabel)
    {
        var openSamples = await CollectGestureBendSamplesAsync(
            dialog,
            side,
            "请自然张开整只手，保持稳定。接下来按提示连续做 5 次：捏合 → 完全张开。",
            GestureCalibrationOpenDurationMs);
        if (dialog.IsCancellationRequested)
        {
            SetPinnedStatusLine("已取消手势校准。", 3);
            return GestureCalibrationAttempt.Cancelled;
        }

        if (openSamples.Count < 8)
        {
            dialog.ShowFailure("没有收集到足够的张开数据。先确认设备在线，再重试一次。");
            SetPinnedStatusLine("手势校准失败：张开阶段没有拿到稳定数据。", 5);
            return GestureCalibrationAttempt.Failed;
        }

        var reference = BuildGesturePinchReference(openSamples, fingerA, fingerB);
        var (pinchRepeats, weakCycles) = await CollectGestureRepeatAggregatesAsync(
            dialog,
            side,
            fingerA,
            fingerB,
            pairLabel,
            reference);
        if (dialog.IsCancellationRequested)
        {
            SetPinnedStatusLine("已取消手势校准。", 3);
            return GestureCalibrationAttempt.Cancelled;
        }

        if (pinchRepeats.Count < GestureCalibrationRepeatCount)
        {
            var reason = weakCycles > 0
                ? $"只完成 {pinchRepeats.Count} / {GestureCalibrationRepeatCount} 次有效捏合，其中 {weakCycles} 次幅度不够。请把 {pairLabel} 捏到底再完全张开。"
                : $"20 秒内只完成 {pinchRepeats.Count} / {GestureCalibrationRepeatCount} 次捏合。请按提示连续捏合，每次都回到张开位置。";
            dialog.ShowFailure(reason);
            SetPinnedStatusLine($"手势校准失败：只完成 {pinchRepeats.Count} / {GestureCalibrationRepeatCount} 次捏合。", 5);
            return GestureCalibrationAttempt.Failed;
        }

        if (!TryCreateGestureCalibration(fingerA, fingerB, openSamples, pinchRepeats, out var calibration, out var failureReason))
        {
            dialog.ShowFailure(failureReason);
            SetPinnedStatusLine($"手势校准失败：{failureReason}", 5);
            return GestureCalibrationAttempt.Failed;
        }

        var binding = GetGestureBinding(side, comboKey);
        binding.Calibration = calibration;
        _configStore.Save(_config);
        PublishRuntimeFrame();
        RefreshUiFromState();
        dialog.ShowSuccess($"已完成 5 次校准：主触发 {binding.Calibration.TriggerThreshold:0.00} / 释放 {binding.Calibration.ReleaseThreshold:0.00}");
        SetPinnedStatusLine($"{handLabel}{pairLabel}手势已校准。", 5);
        return GestureCalibrationAttempt.Success;
    }

    private async Task<List<GestureBendObservation>> CollectGestureBendSamplesAsync(
        GestureCalibrationDialog dialog,
        string side,
        string message,
        int durationMs)
    {
        dialog.ShowSampling(message, durationMs);
        var samples = new List<GestureBendObservation>();
        var deadline = Stopwatch.StartNew();
        while (deadline.ElapsedMilliseconds < durationMs)
        {
            if (dialog.IsCancellationRequested)
            {
                break;
            }

            var bends = TryBuildGestureCalibrationBends(side);
            dialog.UpdateSamplingProgress((int)Math.Clamp(durationMs - deadline.ElapsedMilliseconds, 0, durationMs), bends is not null);
            if (bends is not null)
            {
                samples.Add(new GestureBendObservation { Bends = bends.ToArray() });
            }

            await Task.Delay(GestureCalibrationPollMs);
        }

        return samples;
    }

    /// <summary>
    /// 事件驱动地收集 5 次捏合：每次由「明显偏离张开基线」开始，由「回落到基线」结束。
    /// 单次最多 3 秒（用户捏住不放时按平台段收尾），整轮最多 20 秒。
    /// 掉线期间不计时，避免丢包把已经完成的次数作废。
    /// </summary>
    private async Task<(List<GestureRepeatAggregate> Repeats, int WeakCycles)> CollectGestureRepeatAggregatesAsync(
        GestureCalibrationDialog dialog,
        string side,
        int fingerA,
        int fingerB,
        string pairLabel,
        GesturePinchReference reference)
    {
        var repeats = new List<GestureRepeatAggregate>();
        var weakCycles = 0;
        var cycle = new List<GestureBendObservation>();
        var holding = false;
        var aboveFrames = 0;
        var belowFrames = 0;
        var roundMs = 0;
        var cycleMs = 0;

        dialog.ShowRepeatTracking(pairLabel, GestureCalibrationRepeatCount, 0);

        while (repeats.Count < GestureCalibrationRepeatCount
               && roundMs < GestureCalibrationRoundLimit.TotalMilliseconds
               && !dialog.IsCancellationRequested)
        {
            var bends = TryBuildGestureCalibrationBends(side);
            if (bends is null)
            {
                dialog.UpdateRepeatTracking(repeats.Count, GestureCalibrationRepeatCount, holding ? "保持捏合" : "请张开手掌", 0, false);
                await Task.Delay(GestureCalibrationPollMs);
                continue;
            }

            roundMs += GestureCalibrationPollMs;
            var deviation = JointDeviation(bends, reference, fingerA, fingerB);

            if (!holding)
            {
                aboveFrames = deviation >= reference.EnterThreshold ? aboveFrames + 1 : 0;
                if (aboveFrames >= GesturePinchEnterFrames)
                {
                    holding = true;
                    cycle.Clear();
                    cycleMs = 0;
                    belowFrames = 0;
                }
            }

            if (holding)
            {
                cycleMs += GestureCalibrationPollMs;
                cycle.Add(new GestureBendObservation { Bends = bends.ToArray() });
                belowFrames = deviation <= reference.ExitThreshold ? belowFrames + 1 : 0;

                // 回到基线，或者捏住不放超过单次上限，都算这一次结束。
                if (belowFrames >= GesturePinchExitFrames || cycleMs >= GestureCalibrationRepeatLimit.TotalMilliseconds)
                {
                    var aggregate = TryBuildGestureRepeatAggregate(fingerA, fingerB, cycle, reference, out var weak);
                    if (aggregate is not null)
                    {
                        repeats.Add(aggregate);
                    }
                    else if (weak)
                    {
                        weakCycles++;
                    }

                    holding = false;
                    aboveFrames = 0;
                    belowFrames = 0;
                    cycleMs = 0;
                    cycle.Clear();
                }
            }

            dialog.UpdateRepeatTracking(
                repeats.Count,
                GestureCalibrationRepeatCount,
                holding ? "保持捏合" : "请张开手掌",
                Math.Max(0, deviation),
                true);

            await Task.Delay(GestureCalibrationPollMs);
        }

        return (repeats, weakCycles);
    }

    /// <summary>
    /// 从一次完整周期里取「平台段」做聚合：只保留偏离达到峰值 60% 的帧，
    /// 这样上升/下降斜坡不会把中位数拉低。峰值太小或平台太短的一次直接作废。
    /// </summary>
    private static GestureRepeatAggregate? TryBuildGestureRepeatAggregate(
        int fingerA,
        int fingerB,
        IReadOnlyList<GestureBendObservation> cycle,
        GesturePinchReference reference,
        out bool weak)
    {
        weak = false;
        var peak = 0.0;
        foreach (var observation in cycle)
        {
            peak = Math.Max(peak, JointDeviation(observation.Bends, reference, fingerA, fingerB));
        }

        if (cycle.Count == 0 || peak < reference.EnterThreshold * 2.0)
        {
            weak = true;
            return null;
        }

        var plateauThreshold = peak * GesturePinchPlateauRatio;
        var plateau = cycle
            .Where(item => JointDeviation(item.Bends, reference, fingerA, fingerB) >= plateauThreshold)
            .ToList();
        if (plateau.Count < GesturePinchMinPlateauFrames)
        {
            weak = true;
            return null;
        }

        return BuildGestureRepeatAggregate(fingerA, fingerB, plateau);
    }

    /// <summary>
    /// 张开基线 + 两次采样噪声推出的进入/退出阈值。用 σ 而不是写死数值，
    /// 传感器噪声大或手抖得厉害时阈值会自动抬高。
    /// </summary>
    private static GesturePinchReference BuildGesturePinchReference(
        IReadOnlyList<GestureBendObservation> openSamples,
        int fingerA,
        int fingerB)
    {
        var openBends = new double[5];
        for (var finger = 0; finger < openBends.Length; finger++)
        {
            openBends[finger] = Median(openSamples.Select(item => GetBend(item.Bends, finger)).ToArray());
        }

        var sigmaA = StandardDeviation(openSamples.Select(item => GetBend(item.Bends, fingerA)).ToArray());
        var sigmaB = StandardDeviation(openSamples.Select(item => GetBend(item.Bends, fingerB)).ToArray());
        var sigma = Math.Max(sigmaA, sigmaB);
        var enter = Math.Max(GesturePinchEnterFloor, sigma * GesturePinchEnterSigmaScale);
        var exit = Math.Max(GesturePinchExitFloor, sigma * GesturePinchExitSigmaScale);
        return new GesturePinchReference
        {
            OpenBends = openBends,
            EnterThreshold = enter,
            ExitThreshold = Math.Min(exit, enter * 0.6)
        };
    }

    /// <summary>
    /// 两根目标手指相对张开基线的联合偏离，取较小值：只动一根手指不算捏合。
    /// </summary>
    private static double JointDeviation(IReadOnlyList<double> bends, GesturePinchReference reference, int fingerA, int fingerB)
    {
        var deviationA = GetBend(bends, fingerA) - GetBend(reference.OpenBends, fingerA);
        var deviationB = GetBend(bends, fingerB) - GetBend(reference.OpenBends, fingerB);
        return Math.Min(deviationA, deviationB);
    }

    private static GestureRepeatAggregate BuildGestureRepeatAggregate(
        int fingerA,
        int fingerB,
        IReadOnlyList<GestureBendObservation> samples)
    {
        var supportIndices = GetSupportFingerIndices(fingerA, fingerB);
        var fingerAMedian = Median(samples.Select(item => GetBend(item.Bends, fingerA)).ToArray());
        var fingerBMedian = Median(samples.Select(item => GetBend(item.Bends, fingerB)).ToArray());
        var supportMedians = supportIndices
            .Select(index => Median(samples.Select(item => GetBend(item.Bends, index)).ToArray()))
            .ToArray();

        return new GestureRepeatAggregate
        {
            ThumbMedian = fingerAMedian,
            TargetMedian = fingerBMedian,
            SupportMedians = supportMedians,
            PrimaryScore = ComputePrimaryPreviewScore(fingerAMedian, fingerBMedian)
        };
    }

    private static bool TryCreateGestureCalibration(
        int fingerA,
        int fingerB,
        IReadOnlyList<GestureBendObservation> openSamples,
        IReadOnlyList<GestureRepeatAggregate> pinchRepeats,
        out GestureCalibrationConfig calibration,
        out string failureReason)
    {
        calibration = new GestureCalibrationConfig();
        failureReason = "没有得到足够稳定的捏合数据。";

        if (pinchRepeats.Count < GestureCalibrationMinimumValidRepeats)
        {
            failureReason = "连续 5 次捏合里稳定样本太少，请把动作做得更明显一些。";
            return false;
        }

        var filteredRepeats = RejectGestureRepeatOutliers(pinchRepeats);
        if (filteredRepeats.Count < GestureCalibrationMinimumValidRepeats)
        {
            failureReason = "5 次捏合之间差异太大，系统无法形成稳定模板。";
            return false;
        }

        var supportIndices = GetSupportFingerIndices(fingerA, fingerB);
        var openFingerA = Median(openSamples.Select(item => GetBend(item.Bends, fingerA)).ToArray());
        var openFingerB = Median(openSamples.Select(item => GetBend(item.Bends, fingerB)).ToArray());
        var openSupports = supportIndices
            .Select(index => Median(openSamples.Select(item => GetBend(item.Bends, index)).ToArray()))
            .ToArray();

        var pinchFingerA = Median(filteredRepeats.Select(item => item.ThumbMedian).ToArray());
        var pinchFingerB = Median(filteredRepeats.Select(item => item.TargetMedian).ToArray());
        var pinchSupports = Enumerable.Range(0, supportIndices.Length)
            .Select(index => Median(filteredRepeats.Select(item => item.SupportMedians[index]).ToArray()))
            .ToArray();
        var pinchSupportStdDevs = Enumerable.Range(0, supportIndices.Length)
            .Select(index => StandardDeviation(filteredRepeats.Select(item => item.SupportMedians[index]).ToArray()))
            .ToArray();

        var openPrimary = ComputePrimaryComponent(openFingerA, openFingerB, openFingerA, pinchFingerA, openFingerB, pinchFingerB);
        var pinchPrimarySamples = filteredRepeats
            .Select(item => ComputePrimaryComponent(item.ThumbMedian, item.TargetMedian, openFingerA, pinchFingerA, openFingerB, pinchFingerB))
            .ToArray();
        var pinchPrimary = Median(pinchPrimarySamples);
        var primaryDelta = pinchPrimary - openPrimary;
        if (primaryDelta < 0.10)
        {
            failureReason = "张开和捏合的主动作差异太小，请把这两根手指捏得更明显一些。";
            return false;
        }

        var supportInfluences = Enumerable.Range(0, supportIndices.Length)
            .Select(index =>
            {
                var motionDelta = Math.Abs(pinchSupports[index] - openSupports[index]);
                var consistency = 1.0 - Clamp01(pinchSupportStdDevs[index] / 0.16);
                return Clamp01(0.12 + (Clamp01(motionDelta / 0.22) * 0.48) + (consistency * 0.20));
            })
            .ToArray();

        calibration = new GestureCalibrationConfig
        {
            Calibrated = true,
            FingerA = fingerA,
            FingerB = fingerB,
            CalibrationRepeats = GestureCalibrationRepeatCount,
            OpenScore = Clamp01(openPrimary),
            PinchScore = Clamp01(pinchPrimary),
            TriggerThreshold = Clamp01(openPrimary + (primaryDelta * 0.64)),
            ReleaseThreshold = Clamp01(openPrimary + (primaryDelta * 0.40)),
            ConfidenceThreshold = Clamp01(openPrimary + (primaryDelta * 0.54)),
            ThumbOpenMean = Clamp01(openFingerA),
            ThumbPinchMean = Clamp01(pinchFingerA),
            TargetOpenMean = Clamp01(openFingerB),
            TargetPinchMean = Clamp01(pinchFingerB),
            PrimaryOpenScore = Clamp01(openPrimary),
            PrimaryPinchScore = Clamp01(pinchPrimary),
            SupportOpenMeans = openSupports.Select(Clamp01).ToArray(),
            SupportPinchMeans = pinchSupports.Select(Clamp01).ToArray(),
            SupportPinchStdDevs = pinchSupportStdDevs.Select(item => ClampFiniteLocal(item, 0.08, 0.0, 1.0)).ToArray(),
            SupportInfluences = supportInfluences
        };

        return true;
    }

    private static List<GestureRepeatAggregate> RejectGestureRepeatOutliers(IReadOnlyList<GestureRepeatAggregate> repeats)
    {
        if (repeats.Count <= GestureCalibrationMinimumValidRepeats)
        {
            return repeats.ToList();
        }

        var scores = repeats.Select(item => item.PrimaryScore).ToArray();
        var median = Median(scores);
        var deviations = scores.Select(item => Math.Abs(item - median)).ToArray();
        var mad = Median(deviations);
        var tolerance = Math.Max(0.05, mad * 2.8);
        return repeats
            .Where(item => Math.Abs(item.PrimaryScore - median) <= tolerance)
            .ToList();
    }

    private IReadOnlyList<double>? TryBuildGestureCalibrationBends(string side)
    {
        var cache = SnapshotRuntimeCache(side);
        if (!ResolveRuntimeHandPresent(side, cache) || ResolveRuntimeHandStale(cache))
        {
            return null;
        }

        return BuildHandBends(side, cache);
    }

    private GestureDashboardState BuildGestureDashboardState()
    {
        return new GestureDashboardState
        {
            ProMode = _vm.ProMode,
            Left = BuildGestureHandDashboardState("left", "左手"),
            Right = BuildGestureHandDashboardState("right", "右手")
        };
    }

    private GestureHandDashboardState BuildGestureHandDashboardState(string side, string title)
    {
        var hand = GetGestureHandSettings(side);
        var activeCount = hand.Mappings.Values.Count(item =>
            item.Enabled
            && !string.Equals(item.MappedButton, GestureButtonCatalog.Disabled, StringComparison.OrdinalIgnoreCase));
        var calibratedCount = GestureComboCatalog.Definitions.Count(combo =>
            IsGestureCalibrationValid(combo.Key, GetGestureBinding(side, combo.Key), out _, out _));
        var activeCombo = GestureComboCatalog.Definitions
            .Select(combo => new
            {
                Combo = combo,
                Binding = GetGestureBinding(side, combo.Key),
                Runtime = _gestureRuntimeStateBySide[side][combo.Key]
            })
            .FirstOrDefault(item => item.Runtime.Active);

        string? activeLabel = null;
        if (activeCombo is not null)
        {
            var (activeA, activeB) = ResolveGestureFingers(activeCombo.Combo.Key, activeCombo.Binding);
            activeLabel = GestureComboCatalog.BuildPairLabel(activeA, activeB);
        }

        return new GestureHandDashboardState
        {
            Side = side,
            Title = title,
            Enabled = hand.Enabled,
            Summary = hand.Enabled
                ? $"已启用 {activeCount} / 4 个组合，已完成 {calibratedCount} / 4 个组合校准。"
                : "整只手的手势功能当前处于关闭状态。",
            LiveSummary = BuildGestureLiveSummary(side, hand.Enabled, activeLabel, activeCombo?.Binding?.MappedButton),
            Rows = GestureComboCatalog.Definitions.Select(combo => BuildGestureRowState(side, combo, hand)).ToArray()
        };
    }

    private GestureRowState BuildGestureRowState(string side, GestureComboDefinition combo, GestureHandSettings hand)
    {
        var binding = GetGestureBinding(side, combo.Key);
        var runtime = _gestureRuntimeStateBySide[side][combo.Key];
        var (fingerA, fingerB) = ResolveGestureFingers(combo.Key, binding);
        var calibrated = IsGestureCalibrationValid(combo.Key, binding, out _, out _);
        var stateKind = ResolveGestureStateKind(hand.Enabled, binding, runtime, calibrated);
        var status = BuildGestureStatusText(side, combo.Key, hand.Enabled, binding, runtime, calibrated, _vm.ProMode);
        return new GestureRowState
        {
            Side = side,
            ComboKey = combo.Key,
            ComboLabel = GestureComboCatalog.BuildPairLabel(fingerA, fingerB),
            FingerOptions = GestureComboCatalog.FingerOptions,
            FingerA = fingerA,
            FingerB = fingerB,
            Enabled = binding.Enabled,
            ButtonValue = GestureButtonCatalog.Normalize(binding.MappedButton),
            ButtonLabel = GestureButtonCatalog.GetLabel(side, binding.MappedButton),
            ButtonOptions = GestureButtonCatalog.CreateOptions(side),
            Calibrated = calibrated,
            CalibrationActionLabel = calibrated ? "重新校准" : "开始校准",
            Active = runtime.Active,
            Score = runtime.Score,
            TriggerThreshold = binding.Calibration.TriggerThreshold,
            ReleaseThreshold = binding.Calibration.ReleaseThreshold,
            ConfidenceThreshold = binding.Calibration.ConfidenceThreshold,
            StatusText = status,
            StateKind = stateKind,
            StateLabel = BuildGestureStateLabel(side, binding, runtime, stateKind, calibrated),
            AdvancedText = _vm.ProMode ? BuildGestureAdvancedText(runtime, binding) : string.Empty
        };
    }

    private string BuildGestureStatusText(
        string side,
        string comboKey,
        bool handEnabled,
        GestureBindingConfig binding,
        GestureRuntimeLatchState runtime,
        bool calibrated,
        bool showProMode)
    {
        if (!handEnabled)
        {
            return "先打开这只手的手势功能，当前组合才会参与识别。";
        }

        if (!binding.Enabled)
        {
            return "当前组合还没有启用，选择一个按键映射后就会开始生效。";
        }

        if (string.Equals(binding.MappedButton, GestureButtonCatalog.Disabled, StringComparison.OrdinalIgnoreCase))
        {
            return "当前组合还没有映射到按键。";
        }

        if (!calibrated)
        {
            return binding.Calibration.Calibrated
                ? "这个组合的手指改过了，旧校准不再适用，点右侧的「开始校准」重新记录。"
                : "这个组合还没有校准，点右侧的「开始校准」记录这两根手指的捏合动作。";
        }

        if (!showProMode)
        {
            return runtime.Active
                ? $"当前正在触发 {GestureButtonCatalog.GetLabel(side, binding.MappedButton)}。"
                : $"已经校准完成，捏合时会触发 {GestureButtonCatalog.GetLabel(side, binding.MappedButton)}。";
        }

        return runtime.Active
            ? $"综合 {runtime.Score:0.00}，主判据 {runtime.PrimaryScore:0.00}，当前已经触发。"
            : $"综合 {runtime.Score:0.00}，主判据 {runtime.PrimaryScore:0.00}，还在等待更明确的两指捏合。";
    }

    private static string ResolveGestureStateKind(bool handEnabled, GestureBindingConfig binding, GestureRuntimeLatchState runtime, bool calibrated)
    {
        if (!handEnabled
            || !binding.Enabled
            || string.Equals(binding.MappedButton, GestureButtonCatalog.Disabled, StringComparison.OrdinalIgnoreCase))
        {
            return "disabled";
        }

        if (!calibrated)
        {
            return "needs_calibration";
        }

        return runtime.Active ? "active" : "ready";
    }

    private static string BuildGestureStateLabel(
        string side,
        GestureBindingConfig binding,
        GestureRuntimeLatchState runtime,
        string stateKind,
        bool calibrated)
    {
        return stateKind switch
        {
            "disabled" => string.Equals(binding.MappedButton, GestureButtonCatalog.Disabled, StringComparison.OrdinalIgnoreCase) ? "未映射" : "已关闭",
            "needs_calibration" => calibrated ? "待命" : "待校准",
            "active" => $"触发 {GestureButtonCatalog.GetLabel(side, binding.MappedButton)}",
            _ => "待命"
        };
    }

    private static string BuildGestureAdvancedText(GestureRuntimeLatchState runtime, GestureBindingConfig binding)
    {
        if (!binding.Calibration.Calibrated)
        {
            return string.Empty;
        }

        return $"综合 {runtime.Score:0.00} · 主判据 {runtime.PrimaryScore:0.00} · 辅助 {runtime.SupportScore:0.00} · 触发 {binding.Calibration.TriggerThreshold:0.00} · 释放 {binding.Calibration.ReleaseThreshold:0.00}";
    }

    private static string BuildGestureLiveSummary(string side, bool handEnabled, string? activeComboLabel, string? mappedButton)
    {
        if (!handEnabled)
        {
            return "当前触发：整只手手势已关闭";
        }

        if (!string.IsNullOrWhiteSpace(activeComboLabel) && !string.IsNullOrWhiteSpace(mappedButton))
        {
            return $"当前触发：{activeComboLabel} -> {GestureButtonCatalog.GetLabel(side, mappedButton)}";
        }

        return "当前触发：无";
    }

    private GestureButtonPublishState EvaluateGestureButtons(string side, bool present, bool stale, IReadOnlyList<double> bends)
    {
        var nowUtc = DateTime.UtcNow;
        var hand = GetGestureHandSettings(side);
        var result = new GestureButtonPublishState();
        var metricsByCombo = new Dictionary<string, GestureEvaluationMetrics>(StringComparer.OrdinalIgnoreCase);
        var calibratedByCombo = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        foreach (var combo in GestureComboCatalog.Definitions)
        {
            var binding = GetGestureBinding(side, combo.Key);
            var runtime = _gestureRuntimeStateBySide[side][combo.Key];
            var (fingerA, fingerB) = ResolveGestureFingers(combo.Key, binding);
            var calibrated = IsGestureCalibrationValid(combo.Key, binding, out _, out _);
            calibratedByCombo[combo.Key] = calibrated;
            var metrics = present && !stale && calibrated
                ? ComputeGestureMetrics(fingerA, fingerB, bends, binding.Calibration, runtime)
                : new GestureEvaluationMetrics();
            metricsByCombo[combo.Key] = metrics;
            runtime.RawScore = metrics.ConfidenceScore;
            runtime.PrimaryScore = metrics.PrimaryScore;
            runtime.SupportScore = metrics.SupportScore;
            runtime.StabilityScore = metrics.StabilityScore;
            // 平滑值只用于界面和日志，触发判定一律用上面这些未平滑的分数。
            runtime.Score = SmoothGestureScore(runtime.Score, metrics.ConfidenceScore);
        }

        var dominantCombo = metricsByCombo
            .OrderByDescending(item => item.Value.PrimaryScore)
            .ThenByDescending(item => item.Value.ConfidenceScore)
            .FirstOrDefault();

        foreach (var combo in GestureComboCatalog.Definitions)
        {
            var binding = GetGestureBinding(side, combo.Key);
            var runtime = _gestureRuntimeStateBySide[side][combo.Key];
            var metrics = metricsByCombo[combo.Key];

            var canRun = hand.Enabled
                && binding.Enabled
                && calibratedByCombo[combo.Key]
                && !string.Equals(binding.MappedButton, GestureButtonCatalog.Disabled, StringComparison.OrdinalIgnoreCase)
                && present
                && !stale;

            if (!canRun)
            {
                runtime.Active = false;
                runtime.AboveTriggerSinceUtc = DateTime.MinValue;
                runtime.Score = 0;
                runtime.RawScore = 0;
                runtime.PrimaryScore = 0;
                runtime.SupportScore = 0;
                runtime.StabilityScore = 0;
                continue;
            }

            var suppressedByDominant =
                !runtime.Active
                && !string.IsNullOrWhiteSpace(dominantCombo.Key)
                && !string.Equals(dominantCombo.Key, combo.Key, StringComparison.OrdinalIgnoreCase)
                && dominantCombo.Value.PrimaryScore >= metrics.PrimaryScore + GestureCompetitionMargin;

            if (runtime.Active)
            {
                if (metrics.PrimaryScore <= binding.Calibration.ReleaseThreshold
                    && nowUtc - runtime.ActivatedUtc >= GestureMinHoldWindow)
                {
                    runtime.Active = false;
                    runtime.ReleasedUtc = nowUtc;
                    runtime.AboveTriggerSinceUtc = DateTime.MinValue;
                }
            }
            else
            {
                if (!suppressedByDominant
                    && metrics.PrimaryScore >= binding.Calibration.TriggerThreshold
                    && metrics.ConfidenceScore >= binding.Calibration.ConfidenceThreshold)
                {
                    if (runtime.AboveTriggerSinceUtc == DateTime.MinValue)
                    {
                        runtime.AboveTriggerSinceUtc = nowUtc;
                    }

                    if (nowUtc - runtime.AboveTriggerSinceUtc >= GestureDebounceWindow
                        && (runtime.ReleasedUtc == DateTime.MinValue || nowUtc - runtime.ReleasedUtc >= GestureCooldownWindow))
                    {
                        runtime.Active = true;
                        runtime.ActivatedUtc = nowUtc;
                    }
                }
                else
                {
                    runtime.AboveTriggerSinceUtc = DateTime.MinValue;
                }
            }

            if (!runtime.Active)
            {
                continue;
            }

            switch (GestureButtonCatalog.Normalize(binding.MappedButton))
            {
                case GestureButtonCatalog.Trigger:
                    result.TriggerClick = true;
                    break;
                case GestureButtonCatalog.Grip:
                    result.GripClick = true;
                    break;
                case GestureButtonCatalog.Primary:
                    result.PrimaryClick = true;
                    break;
                case GestureButtonCatalog.Secondary:
                    result.SecondaryClick = true;
                    break;
                case GestureButtonCatalog.System:
                    result.SystemClick = true;
                    break;
            }
        }

        return result;
    }

    private GestureEvaluationMetrics ComputeGestureMetrics(
        int fingerA,
        int fingerB,
        IReadOnlyList<double> bends,
        GestureCalibrationConfig calibration,
        GestureRuntimeLatchState runtime)
    {
        var first = Clamp01(GetBend(bends, fingerA));
        var second = Clamp01(GetBend(bends, fingerB));
        var primary = ComputePrimaryComponent(
            first,
            second,
            calibration.ThumbOpenMean,
            calibration.ThumbPinchMean,
            calibration.TargetOpenMean,
            calibration.TargetPinchMean);
        var primaryProgress = NormalizeBetween(primary, calibration.PrimaryOpenScore, calibration.PrimaryPinchScore);
        var supportIndices = GetSupportFingerIndices(fingerA, fingerB);
        var supportValues = supportIndices.Select(index => Clamp01(GetBend(bends, index))).ToArray();
        var supportScore = ComputeSupportConfidence(primaryProgress, supportValues, calibration);
        var stabilityScore = Clamp01(1.0 - (Math.Abs(primary - runtime.PrimaryScore) * 0.85));
        var confidence = Clamp01(primary * (0.90 + (supportScore * 0.10)) * (0.95 + (stabilityScore * 0.05)));

        return new GestureEvaluationMetrics
        {
            PrimaryScore = primary,
            SupportScore = supportScore,
            StabilityScore = stabilityScore,
            ConfidenceScore = confidence
        };
    }

    private static double ComputePrimaryPreviewScore(double thumb, double target)
    {
        var pairClosure = Math.Sqrt(Math.Max(0, thumb * target));
        var sync = Clamp01(1.0 - (Math.Abs(thumb - target) * 1.18));
        return Clamp01(pairClosure * (0.72 + (sync * 0.28)));
    }

    private static double ComputePrimaryComponent(
        double thumb,
        double target,
        double thumbOpen,
        double thumbPinch,
        double targetOpen,
        double targetPinch)
    {
        var thumbNorm = NormalizeBetween(thumb, thumbOpen, thumbPinch);
        var targetNorm = NormalizeBetween(target, targetOpen, targetPinch);
        var closure = Math.Sqrt(Math.Max(0, thumbNorm * targetNorm));
        var sync = Clamp01(1.0 - (Math.Abs(thumbNorm - targetNorm) * 1.15));
        var openGap = thumbOpen - targetOpen;
        var pinchGap = thumbPinch - targetPinch;
        var gapTolerance = Math.Max(0.10, (Math.Abs(pinchGap - openGap) * 0.55) + 0.08);
        var gapAlignment = Clamp01(1.0 - (Math.Abs((thumb - target) - pinchGap) / gapTolerance));
        return Clamp01(closure * (0.62 + (sync * 0.20) + (gapAlignment * 0.18)));
    }

    private static double ComputeSupportConfidence(
        double primaryProgress,
        IReadOnlyList<double> supportValues,
        GestureCalibrationConfig calibration)
    {
        var weightedScore = 0.0;
        var weightTotal = 0.0;
        for (var index = 0; index < Math.Min(supportValues.Count, calibration.SupportPinchMeans.Length); index++)
        {
            var influence = index < calibration.SupportInfluences.Length
                ? Clamp01(calibration.SupportInfluences[index])
                : 0.2;
            if (influence <= 0.001)
            {
                continue;
            }

            var openMean = index < calibration.SupportOpenMeans.Length ? calibration.SupportOpenMeans[index] : 0.0;
            var pinchMean = index < calibration.SupportPinchMeans.Length ? calibration.SupportPinchMeans[index] : openMean;
            var stdDev = index < calibration.SupportPinchStdDevs.Length ? calibration.SupportPinchStdDevs[index] : 0.08;
            var expected = Lerp(openMean, pinchMean, primaryProgress);
            var tolerance = Math.Max(0.10, (stdDev * 2.8) + (Math.Abs(pinchMean - openMean) * 0.55) + 0.04);
            var closeness = Clamp01(1.0 - (Math.Abs(supportValues[index] - expected) / tolerance));
            weightedScore += closeness * influence;
            weightTotal += influence;
        }

        return weightTotal > 0.0001 ? Clamp01(weightedScore / weightTotal) : 1.0;
    }

    private static double SmoothGestureScore(double previous, double next)
    {
        if (previous <= 0.0001)
        {
            return next;
        }

        var alpha = next >= previous ? GestureRiseAlpha : GestureFallAlpha;
        return Clamp01(previous + ((next - previous) * alpha));
    }

    private static int[] GetSupportFingerIndices(int fingerA, int fingerB)
    {
        return Enumerable.Range(0, 5)
            .Where(index => index != fingerA && index != fingerB)
            .ToArray();
    }

    private static double NormalizeBetween(double value, double open, double pinch)
    {
        var low = Math.Min(open, pinch);
        var high = Math.Max(open, pinch);
        var span = Math.Max(0.06, high - low);
        return Clamp01((value - low) / span);
    }

    private static double GetBend(IReadOnlyList<double> bends, int index)
    {
        if (index < 0 || index >= bends.Count)
        {
            return 0.0;
        }

        var value = bends[index];
        return double.IsFinite(value) ? value : 0.0;
    }

    private static double Clamp01(double value)
    {
        return double.IsFinite(value) ? Math.Clamp(value, 0.0, 1.0) : 0.0;
    }

    private static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
        {
            return 0.0;
        }

        var ordered = values.OrderBy(item => item).ToArray();
        var middle = ordered.Length / 2;
        return ordered.Length % 2 == 0
            ? (ordered[middle - 1] + ordered[middle]) / 2.0
            : ordered[middle];
    }

    private static double StandardDeviation(IReadOnlyList<double> values)
    {
        if (values.Count <= 1)
        {
            return 0.0;
        }

        var mean = values.Average();
        var variance = values.Sum(item => Math.Pow(item - mean, 2)) / values.Count;
        return double.IsFinite(variance) && variance > 0 ? Math.Sqrt(variance) : 0.0;
    }

    private static double ClampFiniteLocal(double value, double fallback, double min, double max)
    {
        return double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
    }

    private List<double> BuildHandBends(string side, RuntimeSideCache cache)
    {
        var bends = new List<double>(5);
        var hand = string.Equals(side, "left", StringComparison.OrdinalIgnoreCase) ? _config.Hands.Left : _config.Hands.Right;
        for (var i = 0; i < FingerNames.Length; i++)
        {
            var fingerName = FingerNames[i];
            var enabled = !hand.Fingers.TryGetValue(fingerName, out var fingerConfig) || fingerConfig.Enabled;
            bends.Add(enabled ? cache.FilteredBends[i] : 0.0);
        }

        return bends;
    }

    private GestureHandSettings GetGestureHandSettings(string side)
    {
        return IsLeftSide(side) ? _config.Gestures.Left : _config.Gestures.Right;
    }

    /// <summary>
    /// 组合里实际生效的两根手指。配置为 -1 时使用槽位默认值，保证旧配置不动也能用。
    /// </summary>
    private static (int A, int B) ResolveGestureFingers(string comboKey, GestureBindingConfig binding)
    {
        var definition = GestureComboCatalog.Get(comboKey);
        var fingerA = NormalizeGestureFinger(binding.FingerA, definition.DefaultFingerA);
        var fingerB = NormalizeGestureFinger(binding.FingerB, definition.DefaultFingerB);
        if (fingerA == fingerB)
        {
            fingerA = definition.DefaultFingerA;
            fingerB = definition.DefaultFingerB;
        }

        return (fingerA, fingerB);
    }

    private static int NormalizeGestureFinger(int value, int fallback)
    {
        return value is >= 0 and <= 4 ? value : fallback;
    }

    private static string GetGestureComboLabel(string comboKey, GestureBindingConfig binding)
    {
        var (fingerA, fingerB) = ResolveGestureFingers(comboKey, binding);
        return GestureComboCatalog.BuildPairLabel(fingerA, fingerB);
    }

    /// <summary>
    /// 校准只在"校准时的两根手指"和"当前配置的两根手指"一致时生效。
    /// 旧版本校准没有记录手指（-1），按槽位默认手指处理。
    /// </summary>
    private static bool IsGestureCalibrationValid(string comboKey, GestureBindingConfig binding, out int fingerA, out int fingerB)
    {
        (fingerA, fingerB) = ResolveGestureFingers(comboKey, binding);
        var calibration = binding.Calibration;
        if (!calibration.Calibrated)
        {
            return false;
        }

        var definition = GestureComboCatalog.Get(comboKey);
        var calibratedA = NormalizeGestureFinger(calibration.FingerA, definition.DefaultFingerA);
        var calibratedB = NormalizeGestureFinger(calibration.FingerB, definition.DefaultFingerB);
        return calibratedA == fingerA && calibratedB == fingerB;
    }

    private GestureBindingConfig GetGestureBinding(string side, string comboKey)
    {
        var hand = GetGestureHandSettings(side);
        var normalizedKey = GestureComboCatalog.Normalize(comboKey);
        if (!hand.Mappings.TryGetValue(normalizedKey, out var binding) || binding is null)
        {
            binding = new GestureBindingConfig();
            hand.Mappings[normalizedKey] = binding;
        }

        binding.Calibration ??= new GestureCalibrationConfig();
        binding.MappedButton = GestureButtonCatalog.Normalize(binding.MappedButton);
        return binding;
    }
}
