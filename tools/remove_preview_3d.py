from pathlib import Path
import shutil

ROOT = Path(".")
CTL = ROOT / "src/OpenFinger.Control"

# 1) 预览页 XAML：只保留卡片（去掉 Viewport3D）
(CTL / "Pages" / "PreviewPage.xaml").write_text('''<UserControl x:Class="OpenFinger.Control.Pages.PreviewPage"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:controls="clr-namespace:OpenFinger.Control.Controls"
             xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
             xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
             mc:Ignorable="d">
    <ScrollViewer VerticalScrollBarVisibility="Auto">
        <StackPanel Margin="40,36,40,36" MaxWidth="1080">
            <controls:PageHeader Title="预览" Description="手部姿态预览。" />

            <Border Style="{StaticResource CardBorderStyle}" Padding="28" MinHeight="320" />
        </StackPanel>
    </ScrollViewer>
</UserControl>
''', encoding="utf-8")
print("rewritten: PreviewPage.xaml (只保留卡片)")

# 2) 代码后置：只保留空壳页
(CTL / "Pages" / "PreviewPage.xaml.cs").write_text('''using System.Windows.Controls;

namespace OpenFinger.Control.Pages;

/// <summary>
/// 预览页：目前只保留页面卡片，3D 模型与蒙皮功能已移除。
/// </summary>
public partial class PreviewPage : UserControl
{
    public PreviewPage()
    {
        InitializeComponent();
    }
}
''', encoding="utf-8")
print("rewritten: PreviewPage.xaml.cs")

# 3) 删除蒙皮模型类
model = CTL / "Core" / "HandModel3D.cs"
if model.exists():
    model.unlink()
    print("deleted: Core/HandModel3D.cs")

# 4) 删除预览用的模型资源
for name in ("hand.fbx", "hand.obj"):
    f = CTL / "Assets" / name
    if f.exists():
        f.unlink()
        print("deleted: Assets/" + name)

# 5) 移除 csproj 里的资源与 AssimpNet 包
csproj = CTL / "OpenFinger.Control.csproj"
t = csproj.read_text(encoding="utf-8")
t = t.replace('    <EmbeddedResource Include="Assets\\hand.obj" />\n', "")
t = t.replace('    <EmbeddedResource Include="Assets\\hand.fbx" />\n', "")
lines = [l for l in t.splitlines(keepends=True) if "AssimpNet" not in l]
t = "".join(lines)
csproj.write_text(t, encoding="utf-8")
print("patched: csproj (移除 hand 资源与 AssimpNet)")

# 6) 移除主窗口里的 UpdateHand 调用
b = CTL / "MainWindow.Backend.cs"
t = b.read_text(encoding="utf-8")
old = '''        // 预览页与校准页同一套写法：由这里周期推送实时手指数据。
        PreviewPageView.UpdateHand(_vm.RightFingers);
'''
if t.count(old) == 1:
    b.write_text(t.replace(old, "", 1), encoding="utf-8")
    print("patched: Backend (移除 UpdateHand 调用)")
else:
    print("warn: UpdateHand 调用未找到")
