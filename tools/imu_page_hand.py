from pathlib import Path

CTL = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control"

# ---------------- 1) 后端：缓存 6 路四元数并推送 ----------------
b = CTL / "MainWindow.Backend.cs"
t = b.read_text(encoding="utf-8")

old = '''    // 最近一帧姿态四元数（通道 0）
    private readonly object _quatLock = new();
    private DateTime _quatUpdatedUtc = DateTime.MinValue;
    private double _quatW = 1, _quatX, _quatY, _quatZ;
    private bool _quatSeen;'''
new = '''    // 最近一帧姿态四元数（6 路：手背 + 五指）
    private readonly object _quatLock = new();
    private readonly DateTime[] _quatUpdatedUtc = new DateTime[6];
    private readonly double[] _quatW = { 1, 1, 1, 1, 1, 1 };
    private readonly double[] _quatX = new double[6];
    private readonly double[] _quatY = new double[6];
    private readonly double[] _quatZ = new double[6];
    private readonly bool[] _quatSeen = new bool[6];'''
if t.count(old) != 1:
    raise SystemExit("quat fields count=" + str(t.count(old)))
t = t.replace(old, new, 1)

old = '''        if (channel != 0)
        {
            return;   // 目前只显示通道 0（手背/单传感器）
        }

        lock (_quatLock)
        {
            _quatW = qw;
            _quatX = qx;
            _quatY = qy;
            _quatZ = qz;
            _quatSeen = true;
            _quatUpdatedUtc = DateTime.UtcNow;
        }'''
new = '''        if (channel < 0 || channel >= _quatW.Length)
        {
            return;
        }

        lock (_quatLock)
        {
            _quatW[channel] = qw;
            _quatX[channel] = qx;
            _quatY[channel] = qy;
            _quatZ[channel] = qz;
            _quatSeen[channel] = true;
            _quatUpdatedUtc[channel] = DateTime.UtcNow;
        }'''
if t.count(old) != 1:
    raise SystemExit("quat handler count=" + str(t.count(old)))
t = t.replace(old, new, 1)

old = '''        double quatW, quatX, quatY, quatZ;
        DateTime quatUtc;
        bool quatSeen;
        lock (_quatLock)
        {
            quatW = _quatW; quatX = _quatX; quatY = _quatY; quatZ = _quatZ;
            quatUtc = _quatUpdatedUtc;
            quatSeen = _quatSeen;
        }

        ImuPageView?.UpdateQuat(quatW, quatX, quatY, quatZ, quatSeen,
            quatUtc == DateTime.MinValue ? double.MaxValue : (DateTime.UtcNow - quatUtc).TotalSeconds);'''
new = '''        var quatW = new double[6];
        var quatX = new double[6];
        var quatY = new double[6];
        var quatZ = new double[6];
        var quatSeen = new bool[6];
        var quatAge = new double[6];
        lock (_quatLock)
        {
            var now = DateTime.UtcNow;
            for (var i = 0; i < 6; i++)
            {
                quatW[i] = _quatW[i];
                quatX[i] = _quatX[i];
                quatY[i] = _quatY[i];
                quatZ[i] = _quatZ[i];
                quatSeen[i] = _quatSeen[i];
                quatAge[i] = _quatUpdatedUtc[i] == DateTime.MinValue
                    ? double.MaxValue
                    : (now - _quatUpdatedUtc[i]).TotalSeconds;
            }
        }

        ImuPageView?.UpdatePoses(quatW, quatX, quatY, quatZ, quatSeen, quatAge);'''
if t.count(old) != 1:
    raise SystemExit("quat push count=" + str(t.count(old)))
t = t.replace(old, new, 1)
b.write_text(t, encoding="utf-8")
print("patched: Backend 6 路姿态缓存")

# ---------------- 2) IMU 页面：删原始数据卡片，改成手形 + 6 个点 ----------------
(CTL / "Pages" / "ImuPage.xaml").write_text('''<UserControl x:Class="OpenFinger.Control.Pages.ImuPage"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:controls="clr-namespace:OpenFinger.Control.Controls"
             xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
             xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
             mc:Ignorable="d"
             Background="{DynamicResource BrushBg}"
             Style="{StaticResource PageTransitionStyle}">
    <ScrollViewer VerticalScrollBarVisibility="Auto">
        <StackPanel Margin="40,36,40,36" MaxWidth="1080">
            <controls:PageHeader x:Name="ImuHeader"
                                Title="IMU"
                                Description="六颗 BMI160 的姿态：手背为参考，五指为相对手背的弯折。" />

            <Border Style="{StaticResource CardBorderStyle}" Padding="24">
                <StackPanel>
                    <Grid Margin="0,0,0,10">
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="*" />
                            <ColumnDefinition Width="Auto" />
                        </Grid.ColumnDefinitions>
                        <TextBlock Text="姿态（互补滤波）" Style="{StaticResource SectionTitleStyle}" Margin="0" />
                        <TextBlock x:Name="QuatStatusText"
                                   Grid.Column="1"
                                   Text="等待数据…"
                                   Foreground="{DynamicResource BrushSubText}"
                                   FontSize="12.5"
                                   VerticalAlignment="Center" />
                    </Grid>

                    <Grid>
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="Auto" />
                            <ColumnDefinition Width="28" />
                            <ColumnDefinition Width="*" />
                        </Grid.ColumnDefinitions>

                        <!-- 手形 + 6 个 IMU 点 -->
                        <Canvas x:Name="HandCanvas" Grid.Column="0" Width="300" Height="340" />

                        <!-- 数值 -->
                        <StackPanel Grid.Column="2" VerticalAlignment="Top">
                            <Grid Margin="0,0,0,12">
                                <Grid.ColumnDefinitions>
                                    <ColumnDefinition Width="86" />
                                    <ColumnDefinition Width="*" />
                                    <ColumnDefinition Width="*" />
                                    <ColumnDefinition Width="*" />
                                </Grid.ColumnDefinitions>
                                <Grid.RowDefinitions>
                                    <RowDefinition Height="Auto" />
                                    <RowDefinition Height="Auto" />
                                    <RowDefinition Height="Auto" />
                                    <RowDefinition Height="Auto" />
                                    <RowDefinition Height="Auto" />
                                    <RowDefinition Height="Auto" />
                                    <RowDefinition Height="Auto" />
                                </Grid.RowDefinitions>

                                <TextBlock Grid.Row="0" Grid.Column="0" Text="位置" style="{x:Null}" Foreground="{DynamicResource BrushSubText}" FontSize="12" Margin="0,0,0,8" />
                                <TextBlock Grid.Row="0" Grid.Column="1" Text="Roll" Foreground="{DynamicResource BrushSubText}" FontSize="12" Margin="0,0,0,8" />
                                <TextBlock Grid.Row="0" Grid.Column="2" Text="Pitch" Foreground="{DynamicResource BrushSubText}" FontSize="12" Margin="0,0,0,8" />
                                <TextBlock Grid.Row="0" Grid.Column="3" Text="Yaw" Foreground="{DynamicResource BrushSubText}" FontSize="12" Margin="0,0,0,8" />

                                <TextBlock Grid.Row="1" Grid.Column="0" Text="手背" Style="{StaticResource InputLabelStyle}" />
                                <TextBlock x:Name="HandRollText" Grid.Row="1" Grid.Column="1" Text="-" FontSize="13" Foreground="{DynamicResource BrushText}" />
                                <TextBlock x:Name="HandPitchText" Grid.Row="1" Grid.Column="2" Text="-" FontSize="13" Foreground="{DynamicResource BrushText}" />
                                <TextBlock x:Name="HandYawText" Grid.Row="1" Grid.Column="3" Text="-" FontSize="13" Foreground="{DynamicResource BrushText}" />

                                <TextBlock Grid.Row="2" Grid.Column="0" Text="拇指" Style="{StaticResource InputLabelStyle}" />
                                <TextBlock x:Name="ThumbRollText" Grid.Row="2" Grid.Column="1" Text="-" FontSize="13" Foreground="{DynamicResource BrushText}" />
                                <TextBlock x:Name="ThumbPitchText" Grid.Row="2" Grid.Column="2" Text="-" FontSize="13" Foreground="{DynamicResource BrushText}" />
                                <TextBlock x:Name="ThumbYawText" Grid.Row="2" Grid.Column="3" Text="-" FontSize="13" Foreground="{DynamicResource BrushText}" />

                                <TextBlock Grid.Row="3" Grid.Column="0" Text="食指" Style="{StaticResource InputLabelStyle}" />
                                <TextBlock x:Name="IndexRollText" Grid.Row="3" Grid.Column="1" Text="-" FontSize="13" Foreground="{DynamicResource BrushText}" />
                                <TextBlock x:Name="IndexPitchText" Grid.Row="3" Grid.Column="2" Text="-" FontSize="13" Foreground="{DynamicResource BrushText}" />
                                <TextBlock x:Name="IndexYawText" Grid.Row="3" Grid.Column="3" Text="-" FontSize="13" Foreground="{DynamicResource BrushText}" />

                                <TextBlock Grid.Row="4" Grid.Column="0" Text="中指" Style="{StaticResource InputLabelStyle}" />
                                <TextBlock x:Name="MiddleRollText" Grid.Row="4" Grid.Column="1" Text="-" FontSize="13" Foreground="{DynamicResource BrushText}" />
                                <TextBlock x:Name="MiddlePitchText" Grid.Row="4" Grid.Column="2" Text="-" FontSize="13" Foreground="{DynamicResource BrushText}" />
                                <TextBlock x:Name="MiddleYawText" Grid.Row="4" Grid.Column="3" Text="-" FontSize="13" Foreground="{DynamicResource BrushText}" />

                                <TextBlock Grid.Row="5" Grid.Column="0" Text="无名指" Style="{StaticResource InputLabelStyle}" />
                                <TextBlock x:Name="RingRollText" Grid.Row="5" Grid.Column="1" Text="-" FontSize="13" Foreground="{DynamicResource BrushText}" />
                                <TextBlock x:Name="RingPitchText" Grid.Row="5" Grid.Column="2" Text="-" FontSize="13" Foreground="{DynamicResource BrushText}" />
                                <TextBlock x:Name="RingYawText" Grid.Row="5" Grid.Column="3" Text="-" FontSize="13" Foreground="{DynamicResource BrushText}" />

                                <TextBlock Grid.Row="6" Grid.Column="0" Text="小指" Style="{StaticResource InputLabelStyle}" />
                                <TextBlock x:Name="PinkyRollText" Grid.Row="6" Grid.Column="1" Text="-" FontSize="13" Foreground="{DynamicResource BrushText}" />
                                <TextBlock x:Name="PinkyPitchText" Grid.Row="6" Grid.Column="2" Text="-" FontSize="13" Foreground="{DynamicResource BrushText}" />
                                <TextBlock x:Name="PinkyYawText" Grid.Row="6" Grid.Column="3" Text="-" FontSize="13" Foreground="{DynamicResource BrushText}" />
                            </Grid>

                            <TextBlock x:Name="QuatText"
                                       Text="q = (1.0000, 0.0000, 0.0000, 0.0000)"
                                       Foreground="{DynamicResource BrushSubText}"
                                       FontSize="12.5"
                                       TextWrapping="Wrap" />
                        </StackPanel>
                    </Grid>
                </StackPanel>
            </Border>
        </StackPanel>
    </ScrollViewer>
</UserControl>
''', encoding="utf-8")
print("rewritten: ImuPage.xaml")
