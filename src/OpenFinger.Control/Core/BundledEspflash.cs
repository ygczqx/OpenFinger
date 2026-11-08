using System.IO;
using System.Reflection;

namespace OpenFinger.Control.Core;

/// <summary>
/// 内置的 espflash 刷写组件。
/// 打包时 espflash.exe 会作为嵌入资源编进程序集，所以即使使用者只拷了 exe、
/// 或者被安全软件把 FirmwareTools 目录清掉，也能在运行时解包出来继续刷写。
/// </summary>
public static class BundledEspflash
{
    private const string ResourceName = "OpenFinger.Control.FirmwareTools.espflash.exe";
    private static readonly object Gate = new();
    private static string? _resolvedPath;

    /// <summary>
    /// 返回可用的 espflash.exe 路径（优先用磁盘上已有的，其次从嵌入资源解包）。
    /// 找不到返回 null。
    /// </summary>
    public static string? EnsureAvailable()
    {
        lock (Gate)
        {
            if (!string.IsNullOrWhiteSpace(_resolvedPath) && File.Exists(_resolvedPath))
            {
                return _resolvedPath;
            }

            foreach (var candidate in EnumerateDiskCandidates())
            {
                if (File.Exists(candidate))
                {
                    _resolvedPath = candidate;
                    return candidate;
                }
            }

            var extracted = TryExtractEmbedded();
            _resolvedPath = extracted;
            return extracted;
        }
    }

    private static IEnumerable<string> EnumerateDiskCandidates()
    {
        var baseDir = AppContext.BaseDirectory;
        yield return Path.Combine(baseDir, "FirmwareTools", "espflash.exe");
        yield return Path.Combine(baseDir, "FirmwareTools", "espflash", "espflash.exe");
        yield return Path.Combine(baseDir, "espflash.exe");

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(local))
        {
            yield return Path.Combine(local, "OpenFinger", "tools", "espflash.exe");
        }
    }

    private static string? TryExtractEmbedded()
    {
        try
        {
            var assembly = Assembly.GetExecutingAssembly();
            using var stream = assembly.GetManifestResourceStream(ResourceName);
            if (stream is null)
            {
                return null;
            }

            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(local))
            {
                return null;
            }

            var dir = Path.Combine(local, "OpenFinger", "tools");
            Directory.CreateDirectory(dir);
            var target = Path.Combine(dir, "espflash.exe");

            // 已存在且大小一致就直接复用（避免每次启动都写 15 MB）
            if (File.Exists(target) && new FileInfo(target).Length == stream.Length)
            {
                return target;
            }

            var temp = target + ".tmp";
            using (var output = File.Create(temp))
            {
                stream.CopyTo(output);
            }

            if (File.Exists(target))
            {
                File.Delete(target);
            }

            File.Move(temp, target);
            return target;
        }
        catch
        {
            return null;
        }
    }
}
