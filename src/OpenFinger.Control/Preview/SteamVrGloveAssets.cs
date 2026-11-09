using System.IO;
using Microsoft.Win32;

namespace OpenFinger.Control.Preview;

/// <summary>
/// 定位 SteamVR 自带的 vr_glove 手套模型。
/// 该模型是 Valve 随 SteamVR 分发的资产，不随我们的安装包分发，只在运行时从本地读取。
/// </summary>
public static class SteamVrGloveAssets
{
    private const string RelativeModelDirectory = @"resources\rendermodels\vr_glove";

    private static readonly object Gate = new();
    private static string? _cachedSteamVrRoot;
    private static bool _searched;

    /// <summary>返回模型文件路径；找不到返回 null。</summary>
    public static string? Find(bool left)
    {
        var root = FindSteamVrRoot();
        if (root is null)
        {
            return null;
        }

        var directory = Path.Combine(root, RelativeModelDirectory);
        var side = left ? "left" : "right";
        string[] names =
        {
            $"vr_glove_{side}_model_slim.glb",
            $"vr_glove_{side}_model.glb",
        };

        foreach (var name in names)
        {
            var candidate = Path.Combine(directory, name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public static string? FindSteamVrRoot()
    {
        lock (Gate)
        {
            if (_searched)
            {
                return _cachedSteamVrRoot;
            }

            _searched = true;
            foreach (var candidate in EnumerateCandidates())
            {
                if (string.IsNullOrWhiteSpace(candidate))
                {
                    continue;
                }

                var root = Path.Combine(candidate, "steamapps", "common", "SteamVR");
                if (Directory.Exists(Path.Combine(root, RelativeModelDirectory)))
                {
                    _cachedSteamVrRoot = root;
                    return root;
                }
            }

            return null;
        }
    }

    private static IEnumerable<string?> EnumerateCandidates()
    {
        var overridden = Environment.GetEnvironmentVariable("OPENFINGER_STEAMVR_PATH");
        if (!string.IsNullOrWhiteSpace(overridden))
        {
            yield return overridden;
        }

        foreach (var key in new[]
                 {
                     (RegistryHive.CurrentUser, RegistryView.Default, @"Software\Valve\Steam", "SteamPath"),
                     (RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Valve\Steam", "InstallPath"),
                     (RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Valve\Steam", "InstallPath"),
                 })
        {
            string? value = null;
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(key.Item1, key.Item2);
                using var subKey = baseKey.OpenSubKey(key.Item3);
                value = subKey?.GetValue(key.Item4) as string;
            }
            catch
            {
                // 读注册表失败就继续试其它候选
            }

            if (!string.IsNullOrWhiteSpace(value))
            {
                yield return value;
            }
        }

        foreach (var drive in new[] { "C", "D", "E", "F", "G" })
        {
            yield return $@"{drive}:\Program Files (x86)\Steam";
            yield return $@"{drive}:\Program Files\Steam";
            yield return $@"{drive}:\Steam";
        }
    }
}
