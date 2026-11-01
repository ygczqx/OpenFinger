from pathlib import Path
cs = Path("src/OpenFinger.Control/MainWindow.xaml.cs")
t = cs.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

if "OnImuTabClick" not in t:
    rep('''    private void OnPreviewTabClick(object sender, RoutedEventArgs e)''',
'''    private void OnImuTabClick(object sender, RoutedEventArgs e)
    {
        NavigateToImu();
    }

    public void NavigateToImu()
    {
        ShowPage(ImuPageView, ImuTabButton);
    }

    private void OnPreviewTabClick(object sender, RoutedEventArgs e)''',
        "导航方法")

if "ImuPageView.Visibility" not in t:
    rep('''        CalibrationPageView.Visibility = Visibility.Collapsed;
        PreviewPageView.Visibility = Visibility.Collapsed;''',
'''        CalibrationPageView.Visibility = Visibility.Collapsed;
        ImuPageView.Visibility = Visibility.Collapsed;
        PreviewPageView.Visibility = Visibility.Collapsed;''',
        "ShowPage 隐藏")

if "ImuTabButton.Style" not in t:
    rep('''        CalibrationTabButton.Style = (Style)FindResource("NavButtonStyle");
        PreviewTabButton.Style = (Style)FindResource("NavButtonStyle");''',
'''        CalibrationTabButton.Style = (Style)FindResource("NavButtonStyle");
        ImuTabButton.Style = (Style)FindResource("NavButtonStyle");
        PreviewTabButton.Style = (Style)FindResource("NavButtonStyle");''',
        "ActivateButton 复位")

cs.write_text(t, encoding="utf-8")
print("written")
