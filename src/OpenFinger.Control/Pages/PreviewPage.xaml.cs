using System.Windows.Controls;

namespace OpenFinger.Control.Pages;

/// <summary>
/// 预览页：内容已清空（保留页面与接口，避免主窗口调用处需要改动）。
/// </summary>
public partial class PreviewPage : UserControl
{
    public PreviewPage()
    {
        InitializeComponent();
    }

    /// <summary>保留接口：主窗口仍会周期调用，这里什么都不做。</summary>
    public void UpdateHand(IReadOnlyList<FingerRuntimeVm>? fingers)
    {
        _ = fingers;
    }
}
