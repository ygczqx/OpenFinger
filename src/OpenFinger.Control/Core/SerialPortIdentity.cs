using Microsoft.Win32;

namespace OpenFinger.Control.Core;

/// <summary>
/// 通过注册表把 COM 口反查成设备来源，用来判断某个串口是不是 ESP 相关设备。
/// 数据来源：HKLM\SYSTEM\CurrentControlSet\Enum\{USB,ACPI,BTHENUM,ROOT}\...\Device Parameters\PortName
/// 不需要打开串口（打开会复位 ESP32-S3 的 USB-CDC），也不需要额外的 NuGet 包。
/// </summary>
public static class SerialPortIdentity
{
    private const string EnumRootPath = @"SYSTEM\CurrentControlSet\Enum";

    /// <summary>可能挂串口的枚举分支。USB 才是 ESP 的正常来源，其余用于排除。</summary>
    private static readonly string[] EnumBranches = { "USB", "ACPI", "BTHENUM", "ROOT", "LPTENUM" };

    /// <summary>
    /// ESP 相关 USB 转串口芯片的 VID 白名单：
    ///   303A = Espressif 原生 USB（S3/C3/S2）
    ///   10C4 = Silicon Labs CP210x
    ///   1A86 = WCH CH340 / CH9102
    ///   0403 = FTDI
    /// </summary>
    private static readonly HashSet<string> EspVendorIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "VID_303A",
        "VID_10C4",
        "VID_1A86",
        "VID_0403"
    };

    /// <summary>VID → 界面上显示的芯片名。</summary>
    private static readonly Dictionary<string, string> VendorLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["VID_303A"] = "Espressif",
        ["VID_10C4"] = "CP210x",
        ["VID_1A86"] = "CH340",
        ["VID_0403"] = "FTDI"
    };

    private static readonly object Gate = new();

    /// <summary>端口 → 来源指纹。USB 口是 "VID_303A"，其余是 "ACPI" / "BTHENUM" / "ROOT"。</summary>
    private static Dictionary<string, string> _sourceByPort = new(StringComparer.OrdinalIgnoreCase);
    private static DateTime _refreshedUtc = DateTime.MinValue;

    /// <summary>注册表查询结果缓存时长。串口插拔不频繁，5 秒足够。</summary>
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(5);

    /// <summary>刷新端口来源映射（带缓存）。注册表查询偶发很慢，尽量在后台线程调用。</summary>
    public static void RefreshIfStale(bool force = false)
    {
        lock (Gate)
        {
            if (!force && (DateTime.UtcNow - _refreshedUtc) < CacheTtl)
            {
                return;
            }
        }

        Dictionary<string, string> map;
        try
        {
            map = ReadSourcesFromRegistry();
        }
        catch
        {
            // 查不到就保持旧数据（不能因为注册表读取失败就把所有口都判成非 ESP）
            return;
        }

        lock (Gate)
        {
            _sourceByPort = map;
            _refreshedUtc = DateTime.UtcNow;
        }
    }

    /// <summary>
    /// 该串口是否可能是 ESP 相关设备。
    /// <para>USB 设备：VID 在白名单内才算。</para>
    /// <para>已知但不是 USB 的（主板串口 / 蓝牙串行 / 虚拟串口）：一律排除 —— 这些永远不可能是 ESP。</para>
    /// <para>完全查不到来源的：返回 true（宁可多显示，也不要漏掉真正要刷的板子）。</para>
    /// </summary>
    public static bool IsEspPort(string port)
    {
        var source = GetSource(port);
        if (string.IsNullOrWhiteSpace(source))
        {
            return true;
        }

        if (source.StartsWith("VID_", StringComparison.OrdinalIgnoreCase))
        {
            return EspVendorIds.Contains(NormalizeVendorId(source));
        }

        // ACPI / BTHENUM / ROOT 等：不是 USB 串口，不可能是 ESP
        return false;
    }

    /// <summary>拿到端口来源指纹；查不到返回 null。</summary>
    public static string? GetSource(string port)
    {
        if (string.IsNullOrWhiteSpace(port))
        {
            return null;
        }

        lock (Gate)
        {
            return _sourceByPort.TryGetValue(port, out var source) ? source : null;
        }
    }

    /// <summary>把来源翻译成界面标签片段，例如 "Espressif"；非 ESP 或未知返回 null。</summary>
    public static string? GetVendorLabel(string port)
    {
        var source = GetSource(port);
        if (string.IsNullOrWhiteSpace(source)
            || !source.StartsWith("VID_", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return VendorLabels.TryGetValue(NormalizeVendorId(source), out var label) ? label : null;
    }

    /// <summary>
    /// 注册表里的键名可能是 "VID_303A&PID_1001&MI_00"（带 PID / 接口号后缀），
    /// 白名单只认 "VID_303A"，所以这里只取第一个 '&amp;' 之前的部分。
    /// </summary>
    private static string NormalizeVendorId(string rawKeyName)
    {
        var ampersand = rawKeyName.IndexOf('&');
        return (ampersand > 0 ? rawKeyName[..ampersand] : rawKeyName).Trim();
    }

    private static Dictionary<string, string> ReadSourcesFromRegistry()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        using var enumRoot = Registry.LocalMachine.OpenSubKey(EnumRootPath);
        if (enumRoot is null)
        {
            return result;
        }

        foreach (var branchName in EnumBranches)
        {
            using var branch = enumRoot.OpenSubKey(branchName);
            if (branch is null)
            {
                continue;
            }

            foreach (var deviceKeyName in branch.GetSubKeyNames())
            {
                // USB 分支下第一层就是 VID_xxxx&...；其它分支第一层是设备类，再往下一层才是实例
                var isVidLevel = deviceKeyName.StartsWith("VID_", StringComparison.OrdinalIgnoreCase);
                if (isVidLevel)
                {
                    CollectPorts(branch, deviceKeyName, deviceKeyName, result);
                }
                else
                {
                    CollectPorts(branch, deviceKeyName, branchName, result);
                }
            }
        }

        return result;
    }

    /// <summary>在 branch\childName 下枚举实例，把 PortName 记到 result（source 作为来源指纹）。</summary>
    private static void CollectPorts(
        RegistryKey branch,
        string childName,
        string source,
        Dictionary<string, string> result)
    {
        using var child = branch.OpenSubKey(childName);
        if (child is null)
        {
            return;
        }

        foreach (var instanceName in child.GetSubKeyNames())
        {
            using var instance = child.OpenSubKey(instanceName);
            using var parameters = instance?.OpenSubKey("Device Parameters");
            if (parameters?.GetValue("PortName") is not string portName
                || string.IsNullOrWhiteSpace(portName))
            {
                continue;
            }

            // 同一个 COM 口理论上只属于一个设备；重复时保留首次结果即可。
            // USB 来源优先于其它分支（ACPI/ROOT 里偶尔会出现同一个 COM 的残留项）。
            if (result.TryGetValue(portName, out var existing)
                && existing.StartsWith("VID_", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            result[portName] = source;
        }
    }
}
