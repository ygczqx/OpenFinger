using System.Diagnostics;
using OpenFinger.Control.Core;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace OpenFinger.Control;

public sealed class FirmwareBundleFileManifest
{
    [JsonPropertyName("file")]
    public string File { get; set; } = string.Empty;

    [JsonPropertyName("offset")]
    public string Offset { get; set; } = "0x0000";
}

public sealed class FirmwareBundleProfileManifest
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "官方推荐预设";

    [JsonPropertyName("thumb_pin")]
    public int ThumbPin { get; set; }

    [JsonPropertyName("index_pin")]
    public int IndexPin { get; set; } = 1;

    [JsonPropertyName("middle_pin")]
    public int MiddlePin { get; set; } = 2;

    [JsonPropertyName("ring_pin")]
    public int RingPin { get; set; } = 3;

    [JsonPropertyName("pinky_pin")]
    public int PinkyPin { get; set; } = 4;

    [JsonPropertyName("tracking_switch_pin")]
    public int TrackingSwitchPin { get; set; } = -1;

    [JsonPropertyName("tracking_switch_mode")]
    public string TrackingSwitchMode { get; set; } = "disabled";

    [JsonPropertyName("joystick_vrx_pin")]
    public int JoystickVrxPin { get; set; } = -1;

    [JsonPropertyName("joystick_vry_pin")]
    public int JoystickVryPin { get; set; } = -1;

    [JsonPropertyName("joystick_sw_pin")]
    public int JoystickSwPin { get; set; } = -1;

    [JsonPropertyName("battery_adc_pin")]
    public int BatteryAdcPin { get; set; } = -1;

    [JsonPropertyName("button_system_pin")]
    public int ButtonSystemPin { get; set; } = -1;

    [JsonPropertyName("button_a_pin")]
    public int ButtonAPin { get; set; } = -1;

    [JsonPropertyName("button_b_pin")]
    public int ButtonBPin { get; set; } = -1;

    [JsonPropertyName("battery_charge_pin")]
    public int BatteryChargePin { get; set; } = -1;

    // IMU 固件包的推荐接线：单颗 BMI160 放在 slot0（手背），其余位置留空。
    // 内置 IMU 包带上这两个字段，IMU 刷写对话框就能按包里的默认值预填，
    // 而不是永远从 "-1,-1,-1,-1,-1,-1"（"不使用"）开始。
    [JsonPropertyName("imu_sda")]
    public int ImuSdaPin { get; set; } = -1;

    [JsonPropertyName("imu_scl")]
    public int ImuSclPin { get; set; } = -1;

    [JsonPropertyName("imu_hz")]
    public int ImuHz { get; set; } = 50;
}

public sealed class FirmwareBundleManifest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("display_name")]
    public string DisplayName { get; set; } = string.Empty;

    [JsonPropertyName("target")]
    public string Target { get; set; } = FirmwareTargetCatalog.Esp32C3;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("report_rate_hz")]
    public int ReportRateHz { get; set; } = 30;

    [JsonPropertyName("boot_hint")]
    public string BootHint { get; set; } = string.Empty;

    [JsonPropertyName("default_profile")]
    public FirmwareBundleProfileManifest DefaultProfile { get; set; } = new();

    [JsonPropertyName("bootloader")]
    public FirmwareBundleFileManifest Bootloader { get; set; } = new();

    [JsonPropertyName("partitions")]
    public FirmwareBundleFileManifest Partitions { get; set; } = new();

    [JsonPropertyName("firmware")]
    public FirmwareBundleFileManifest Firmware { get; set; } = new();

    [JsonIgnore]
    public string ManifestPath { get; set; } = string.Empty;

    [JsonIgnore]
    public string DirectoryPath => Path.GetDirectoryName(ManifestPath) ?? string.Empty;

    [JsonIgnore]
    /// <summary>
    /// 下拉列表里显示的名字：把"固件"换成 "_"，并把 "_" 两边的空格去掉。
    /// 例：ESP32-S3 SuperMini POT 固件 0.3.3 → ESP32-S3 SuperMini POT_0.3.3
    /// </summary>
    public string Summary
    {
        get
        {
            var name = (DisplayName ?? string.Empty).Replace("固件", "_", StringComparison.Ordinal);

            // 只收掉 "_" 两边的空格，保留其它空格（如 "ESP32-S3 SuperMini"）
            name = System.Text.RegularExpressions.Regex.Replace(name, @"\s*_\s*", "_");
            return name.Trim();
        }
    }
}

public static class FirmwareCatalogService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static string ResolveBundledDirectory()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "FirmwarePackages"),
            Path.Combine(FirmwareTools.ResolveRepositoryRoot(), "src", "OpenFinger.Control", "FirmwarePackages")
        };

        return candidates.FirstOrDefault(Directory.Exists) ?? candidates[0];
    }

    /// <summary>
    /// 固件页只使用随程序发布的内置固件包，不再读取外部清单或在线目录。
    /// </summary>
    public static Task<IReadOnlyList<FirmwareBundleManifest>> LoadBundledCatalogAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(LoadFromPath(ResolveBundledDirectory()));
    }

    public static FirmwarePackageVm ToPackageVm(FirmwareBundleManifest manifest)
    {
        return new FirmwarePackageVm
        {
            Id = manifest.Id,
            DisplayName = manifest.DisplayName,
            Target = FirmwareTargetCatalog.NormalizeTarget(manifest.Target),
            Version = manifest.Version,
            ReportRateHz = manifest.ReportRateHz,
            ManifestPath = manifest.ManifestPath,
            ProfileName = string.IsNullOrWhiteSpace(manifest.DefaultProfile?.Name) ? "官方推荐预设" : manifest.DefaultProfile.Name,
            Summary = manifest.Summary,
            BootHint = string.IsNullOrWhiteSpace(manifest.BootHint) ? FirmwareTargetCatalog.Get(manifest.Target).BootHint : manifest.BootHint
        };
    }

    public static FirmwareBundleManifest LoadManifestOrThrow(string manifestPath)
    {
        var manifest = LoadManifestFromFile(manifestPath);
        if (manifest is null)
        {
            throw new InvalidOperationException("固件包清单无效。");
        }

        return manifest;
    }

    private static IReadOnlyList<FirmwareBundleManifest> LoadFromPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Array.Empty<FirmwareBundleManifest>();
        }

        var manifests = new List<FirmwareBundleManifest>();
        if (!Directory.Exists(path))
        {
            return manifests;
        }

        foreach (var manifestPath in Directory.EnumerateFiles(path, "manifest.json", SearchOption.AllDirectories))
        {
            var manifest = LoadManifestFromFile(manifestPath);
            if (manifest is not null)
            {
                manifests.Add(manifest);
            }
        }

        return manifests
            .OrderBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Version, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static FirmwareBundleManifest? LoadManifestFromFile(string manifestPath)
    {
        if (!File.Exists(manifestPath))
        {
            return null;
        }

        var manifest = JsonSerializer.Deserialize<FirmwareBundleManifest>(File.ReadAllText(manifestPath, Encoding.UTF8), JsonOptions);
        if (manifest is null || string.IsNullOrWhiteSpace(manifest.Id))
        {
            return null;
        }

        manifest.Target = FirmwareTargetCatalog.NormalizeTarget(manifest.Target);
        manifest.ReportRateHz = Math.Clamp(manifest.ReportRateHz <= 0 ? FirmwareTargetCatalog.Get(manifest.Target).DefaultReportRateHz : manifest.ReportRateHz, 10, 240);
        manifest.BootHint = string.IsNullOrWhiteSpace(manifest.BootHint) ? FirmwareTargetCatalog.Get(manifest.Target).BootHint : manifest.BootHint;
        manifest.ManifestPath = manifestPath;
        manifest.DefaultProfile ??= new FirmwareBundleProfileManifest();
        manifest.Bootloader ??= new FirmwareBundleFileManifest();
        manifest.Partitions ??= new FirmwareBundleFileManifest();
        manifest.Firmware ??= new FirmwareBundleFileManifest();
        return manifest;
    }
}

public static class FirmwareToolClient
{
    public static string ResolveExecutable()
    {
        var repoRoot = FirmwareTools.ResolveRepositoryRoot();
        var candidates = new[]
        {
            Path.Combine(repoRoot, "build", "Debug", "openfinger_firmware_tool.exe"),
            Path.Combine(repoRoot, "build", "Release", "openfinger_firmware_tool.exe")
            ,
            Path.Combine(AppContext.BaseDirectory, "openfinger_firmware_tool.exe")
        };

        var exe = candidates.FirstOrDefault(File.Exists);
        if (string.IsNullOrWhiteSpace(exe))
        {
            throw new FileNotFoundException("没有找到 openfinger_firmware_tool.exe。");
        }

        return exe;
    }

    /// <summary>
    /// 带进度回调地运行固件工具：逐行读取 stdout，遇到 [stage] xxx 就叫一次回调，
    /// 最后仍然返回完整 JSON（工具最后一行才是 JSON）。
    /// </summary>
    public static async Task<JsonObject> RunJsonAsync(
        string[] arguments,
        Action<string>? onOutputLine)
    {
        var executable = ResolveExecutable();
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        var bundledEspflash = BundledEspflash.EnsureAvailable();
        if (!string.IsNullOrWhiteSpace(bundledEspflash))
        {
            startInfo.Environment["OPENFINGER_ESPFLASH"] = bundledEspflash;
        }

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("无法启动固件刷写器。");

        var stdout = new System.Text.StringBuilder();
        var stderrTask = process.StandardError.ReadToEndAsync();

        while (await process.StandardOutput.ReadLineAsync() is { } line)
        {
            stdout.AppendLine(line);
            onOutputLine?.Invoke(line);
        }

        await process.WaitForExitAsync();
        var error = (await stderrTask).Trim();
        var output = stdout.ToString().Trim();
        var payload = string.IsNullOrWhiteSpace(output) ? error : output;

        // 工具最后一行才是 JSON，前面是日志
        var jsonLine = output
            .Split('\n')
            .Select(item => item.Trim())
            .LastOrDefault(item => item.StartsWith("{", StringComparison.Ordinal));
        var candidate = jsonLine ?? payload;

        if (string.IsNullOrWhiteSpace(candidate))
        {
            throw new InvalidOperationException("固件刷写器没有返回任何内容。");
        }

        var node = JsonNode.Parse(candidate) as JsonObject;
        if (node is null)
        {
            throw new InvalidOperationException(payload);
        }

        if (node["stderr"] is null && !string.IsNullOrWhiteSpace(error))
        {
            node["stderr"] = error;
        }

        return node;
    }

    public static async Task<JsonObject> RunJsonAsync(params string[] arguments)
    {
        var executable = ResolveExecutable();
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        // 让固件工具用我们解包出来的 espflash（杀软删掉 FirmwareTools 时也能用）
        var bundledEspflash = BundledEspflash.EnsureAvailable();
        if (!string.IsNullOrWhiteSpace(bundledEspflash))
        {
            startInfo.Environment["OPENFINGER_ESPFLASH"] = bundledEspflash;
        }

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("无法启动固件刷写器。");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var output = (await stdout).Trim();
        var error = (await stderr).Trim();
        var payload = string.IsNullOrWhiteSpace(output) ? error : output;
        if (string.IsNullOrWhiteSpace(payload))
        {
            throw new InvalidOperationException("固件刷写器没有返回任何内容。");
        }

        var node = JsonNode.Parse(payload) as JsonObject;
        if (node is null)
        {
            throw new InvalidOperationException(payload);
        }

        if (node["stderr"] is null && !string.IsNullOrWhiteSpace(error))
        {
            node["stderr"] = error;
        }

        return node;
    }
}
