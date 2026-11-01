from pathlib import Path
p = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml")
t = p.read_text(encoding="utf-8")
start = t.find('                            <!-- 可编辑下拉框：点开可选历史 Wi-Fi')
end = t.find('                            </ComboBox>', start)
if start < 0 or end < 0:
    raise SystemExit("combo block not found")
end += len('                            </ComboBox>\n')
new_block = '''                            <!-- 主题文本框 + 历史按钮：避免可编辑 ComboBox 内部 TextBox 不听主题色的白底问题。 -->
                            <Grid Margin="0,0,0,14">
                                <Grid.ColumnDefinitions>
                                    <ColumnDefinition Width="*" />
                                    <ColumnDefinition Width="8" />
                                    <ColumnDefinition Width="Auto" />
                                </Grid.ColumnDefinitions>
                                <TextBox x:Name="SsidTextBox"
                                         Grid.Column="0"
                                         Style="{StaticResource TextInputStyle}"
                                         Text="{Binding Ssid, UpdateSourceTrigger=PropertyChanged}" />
                                <Button x:Name="WifiHistoryButton"
                                        Grid.Column="2"
                                        Content="历史 ▾"
                                        Height="36"
                                        MinWidth="72"
                                        Padding="10,0"
                                        Click="OnWifiHistoryButtonClick" />
                            </Grid>
'''
t = t[:start] + new_block + t[end:]
p.write_text(t, encoding="utf-8")
print("patched: SSID field -> TextBox + history button")

c = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml.cs")
t = c.read_text(encoding="utf-8")
old = """    private void ReloadWifiHistory()
    {
        WifiSsidComboBox.ItemsSource = OpenFinger.Control.Core.WifiHistoryStore.Load()
            .Select(entry => new ComboBoxItem { Content = entry.Ssid, Tag = entry.Password })
            .ToList();
    }

    // 每次展开都重新读一次文件，避免"页面加载后新保存的历史不显示"。
    private void OnWifiHistoryDropDownOpened(object? sender, EventArgs e)
    {
        ReloadWifiHistory();
    }

    private void OnWifiHistorySelected(object sender, SelectionChangedEventArgs e)
    {
        if (WifiSsidComboBox.SelectedItem is ComboBoxItem { Tag: string password })
        {
            WifiPasswordTextBox.Text = password;
        }
    }
"""
new = """    // 点"历史 ▾"时用最新文件内容重建菜单，保证刚保存的 Wi-Fi 立刻可见。
    private void OnWifiHistoryButtonClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        var history = OpenFinger.Control.Core.WifiHistoryStore.Load();
        if (history.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = "（还没有历史记录）", IsEnabled = false });
        }
        else
        {
            foreach (var entry in history)
            {
                var item = new MenuItem { Header = entry.Ssid };
                var ssid = entry.Ssid;
                var password = entry.Password;
                item.Click += (_, _) =>
                {
                    SsidTextBox.Text = ssid;
                    WifiPasswordTextBox.Text = password;
                };
                menu.Items.Add(item);
            }
        }

        menu.PlacementTarget = WifiHistoryButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }
"""
if t.count(old) != 1:
    raise SystemExit("cs block count=" + str(t.count(old)))
t = t.replace(old, new, 1)
c.write_text(t, encoding="utf-8")
print("patched: history button menu")
