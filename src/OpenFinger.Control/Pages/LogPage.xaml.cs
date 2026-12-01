namespace OpenFinger.Control.Pages;

public partial class LogPage : UserControl
{
    public LogPage()
    {
        InitializeComponent();
    }

    public void UpdateLogs(string friendlyLog, string rawLog)
    {
        FriendlyLogTextBox.Text = friendlyLog;
        RawLogTextBox.Text = rawLog;
    }

    private void OnClearLogClick(object sender, RoutedEventArgs e)
    {
        GetOwnerWindow()?.ClearAllLogs();
    }

    private MainWindow? GetOwnerWindow()
    {
        return Window.GetWindow(this) as MainWindow;
    }
}
