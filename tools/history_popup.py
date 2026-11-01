from pathlib import Path

p = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml")
t = p.read_text(encoding="utf-8")

# 1) 删掉 ContextMenu 资源块
start = t.find('                            <Grid.Resources>')
end = t.find('                            </Grid.Resources>', start)
if start < 0 or end < 0:
    raise SystemExit("resources block not found")
end += len('                            </Grid.Resources>\n')
t = t[:start] + t[end:]

# 2) 在按钮后面加一个完全主题化的 Popup + ListBox
anchor = '''                                <Button x:Name="WifiHistoryButton"'''
idx = t.find(anchor)
if idx < 0:
    raise SystemExit("button not found")
btn_end = t.find('/>\n', idx) + len('/>\n')
popup = '''
                                <!-- 历史下拉：完全用主题画刷自绘，避免系统默认菜单的半白半黑。 -->
                                <Popup x:Name="WifiHistoryPopup"
                                       Grid.Column="0"
                                       PlacementTarget="{Binding ElementName=WifiHistoryButton}"
                                       Placement="Bottom"
                                       StaysOpen="False"
                                       AllowsTransparency="True">
                                    <Border Background="{DynamicResource BrushPanel}"
                                            BorderBrush="{DynamicResource BrushBorder}"
                                            BorderThickness="1"
                                            CornerRadius="6"
                                            Padding="4"
                                            MinWidth="180">
                                        <ListBox x:Name="WifiHistoryList"
                                                 Background="Transparent"
                                                 BorderThickness="0"
                                                 Foreground="{DynamicResource BrushText}"
                                                 MaxHeight="220"
                                                 ScrollViewer.HorizontalScrollBarVisibility="Disabled"
                                                 SelectionChanged="OnWifiHistoryItemSelected">
                                            <ListBox.ItemContainerStyle>
                                                <Style TargetType="ListBoxItem">
                                                    <Setter Property="Foreground" Value="{DynamicResource BrushText}" />
                                                    <Setter Property="Padding" Value="12,8" />
                                                    <Setter Property="Template">
                                                        <Setter.Value>
                                                            <ControlTemplate TargetType="ListBoxItem">
                                                                <Border x:Name="Bd" Background="Transparent" CornerRadius="4">
                                                                    <ContentPresenter Margin="{TemplateBinding Padding}" VerticalAlignment="Center" />
                                                                </Border>
                                                                <ControlTemplate.Triggers>
                                                                    <Trigger Property="IsMouseOver" Value="True">
                                                                        <Setter TargetName="Bd" Property="Background" Value="{DynamicResource BrushInput}" />
                                                                    </Trigger>
                                                                </ControlTemplate.Triggers>
                                                            </ControlTemplate>
                                                        </Setter.Value>
                                                    </Setter>
                                                </Style>
                                            </ListBox.ItemContainerStyle>
                                        </ListBox>
                                    </Border>
                                </Popup>
'''
t = t[:btn_end] + popup + t[btn_end:]
p.write_text(t, encoding="utf-8")
print("patched: XAML popup list")

c = Path("src/OpenFinger.Control/Pages/DevicesPage.xaml.cs")
t = c.read_text(encoding="utf-8")
s = t.find("    // 点\"历史 ▾\"时用最新文件内容重建菜单")
e = t.find("\n    }\n", t.find("menu.IsOpen = true;", s))
if s < 0 or e < 0:
    raise SystemExit("handler block not found")
e += len("\n    }\n")
new_handler = '''    // 点"历史 ▾"时用最新文件内容重建列表，保证刚保存的 Wi-Fi 立刻可见。
    private void OnWifiHistoryButtonClick(object sender, RoutedEventArgs e)
    {
        var history = OpenFinger.Control.Core.WifiHistoryStore.Load();
        WifiHistoryList.ItemsSource = history
            .Select(entry => new HistoryItem { Ssid = entry.Ssid, Password = entry.Password })
            .ToList();
        WifiHistoryPopup.IsOpen = history.Count > 0;
        if (history.Count == 0)
        {
            WifiHistoryPopup.IsOpen = false;
            return;
        }

        WifiHistoryPopup.IsOpen = true;
    }

    private void OnWifiHistoryItemSelected(object sender, SelectionChangedEventArgs e)
    {
        if (WifiHistoryList.SelectedItem is not HistoryItem item)
        {
            return;
        }

        SsidTextBox.Text = item.Ssid;
        WifiPasswordTextBox.Text = item.Password;
        WifiHistoryPopup.IsOpen = false;
        WifiHistoryList.SelectedItem = null;
    }

    private sealed class HistoryItem
    {
        public string Ssid { get; init; } = string.Empty;

        public string Password { get; init; } = string.Empty;

        public override string ToString() => Ssid;
    }
'''
t = t[:s] + new_handler + t[e:]
c.write_text(t, encoding="utf-8")
print("patched: code-behind popup logic")
