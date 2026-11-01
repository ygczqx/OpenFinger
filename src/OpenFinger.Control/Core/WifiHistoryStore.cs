using System.IO;
using System.Text.Json;

namespace OpenFinger.Control.Core;

public sealed record WifiHistoryEntry(string Ssid, string Password);

/// <summary>
/// 记住最近用过的 Wi-Fi 名称/密码，避免每次配网重复输入。
/// 只存在本机 %LOCALAPPDATA%\OpenFinger\wifi_history.json。
/// </summary>
public static class WifiHistoryStore
{
    private const int MaxEntries = 6;
    private static readonly object Gate = new();

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OpenFinger",
        "wifi_history.json");

    public static IReadOnlyList<WifiHistoryEntry> Load()
    {
        try
        {
            lock (Gate)
            {
                if (!File.Exists(FilePath))
                {
                    return Array.Empty<WifiHistoryEntry>();
                }

                var json = File.ReadAllText(FilePath);
                return JsonSerializer.Deserialize<List<WifiHistoryEntry>>(json) ?? new List<WifiHistoryEntry>();
            }
        }
        catch
        {
            return Array.Empty<WifiHistoryEntry>();
        }
    }

    public static void Remember(string? ssid, string? password)
    {
        if (string.IsNullOrWhiteSpace(ssid) || string.IsNullOrWhiteSpace(password))
        {
            return;
        }

        try
        {
            lock (Gate)
            {
                var list = Load()
                    .Where(entry => !string.Equals(entry.Ssid, ssid.Trim(), StringComparison.OrdinalIgnoreCase))
                    .ToList();
                list.Insert(0, new WifiHistoryEntry(ssid.Trim(), password));
                if (list.Count > MaxEntries)
                {
                    list = list.Take(MaxEntries).ToList();
                }

                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }));
            }
        }
        catch
        {
            // 记不住历史不影响配网本身。
        }
    }
}
