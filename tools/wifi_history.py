"""Wi-Fi history for the devices page.

- new Core/WifiHistoryStore.cs (up to 6 ssid/password pairs, JSON in %LOCALAPPDATA%\OpenFinger)
- SSID input becomes an editable ComboBox; picking a history entry fills the password
- every successful provisioning remembers the pair
"""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CTL = ROOT / "src" / "OpenFinger.Control"

# ---------- 1) store ----------
(CTL / "Core" / "WifiHistoryStore.cs").write_text('''using System.IO;
using System.Text.Json;

namespace OpenFinger.Control.Core;

public sealed record WifiHistoryEntry(string Ssid, string Password);

/// <summary>
/// 记住最近用过的 Wi-Fi 名称/密码，避免每次配网重复输入。
/// 只存在本机 %LOCALAPPDATA%\\OpenFinger\\wifi_history.json。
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
''', encoding="utf-8")
print("created: Core/WifiHistoryStore.cs")

# ---------- 2) XAML ----------
page = CTL / "Pages" / "DevicesPage.xaml"
t = page.read_text(encoding="utf-8")
old = '''                            <TextBlock Text="Wi-Fi 名称 (SSID)" Style="{StaticResource InputLabelStyle}" />
                            <TextBox Style="{StaticResource TextInputStyle}"
                                     Text="{Binding Ssid, UpdateSourceTrigger=PropertyChanged}"
                                     Margin="0,0,0,14" />
'''
new = '''                            <TextBlock Text="Wi-Fi 名称 (SSID)" Style="{StaticResource InputLabelStyle}" />
                            <!-- 可编辑下拉框：点开可选历史 Wi-Fi，选中会自动填密码；也可以直接手输新名称。 -->
                            <ComboBox x:Name="WifiSsidComboBox"
                                      IsEditable="True"
                                      Text="{Binding Ssid, UpdateSourceTrigger=PropertyChanged}"
                                      SelectionChanged="OnWifiHistorySelected"
                                      Margin="0,0,0,14" />
'''
if t.count(old) != 1:
    raise SystemExit(f"xaml anchor count={t.count(old)}")
page.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: DevicesPage.xaml")

# ---------- 3) code-behind ----------
cs = CTL / "Pages" / "DevicesPage.xaml.cs"
t = cs.read_text(encoding="utf-8")
old = '''    public DevicesPage()
    {
        InitializeComponent();
    }
'''
new = '''    public DevicesPage()
    {
        InitializeComponent();
        Loaded += (_, _) => ReloadWifiHistory();
    }

    private void ReloadWifiHistory()
    {
        WifiSsidComboBox.ItemsSource = OpenFinger.Control.Core.WifiHistoryStore.Load()
            .Select(entry => new ComboBoxItem { Content = entry.Ssid, Tag = entry.Password })
            .ToList();
    }

    private void OnWifiHistorySelected(object sender, SelectionChangedEventArgs e)
    {
        if (WifiSsidComboBox.SelectedItem is ComboBoxItem { Tag: string password })
        {
            WifiPasswordTextBox.Text = password;
        }
    }
'''
if t.count(old) != 1:
    raise SystemExit(f"cs anchor count={t.count(old)}")
cs.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: DevicesPage.xaml.cs")

# ---------- 4) remember on successful provisioning ----------
back = CTL / "MainWindow.Backend.cs"
t = back.read_text(encoding="utf-8")
old = "        var command = OpenFingerWire.BuildProvisionCommand(_vm.Ssid, wifiPassword, hostIp, udpPort, adcMask, _vm.Role);\n"
new = ("        var command = OpenFingerWire.BuildProvisionCommand(_vm.Ssid, wifiPassword, hostIp, udpPort, adcMask, _vm.Role);\n"
       "        // 记录到本机历史，下次配网可直接从下拉框选，不必再输密码。\n"
       "        Core.WifiHistoryStore.Remember(_vm.Ssid, wifiPassword);\n")
if t.count(old) != 1:
    raise SystemExit(f"backend anchor count={t.count(old)}")
back.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: MainWindow.Backend.cs")
print("done")
