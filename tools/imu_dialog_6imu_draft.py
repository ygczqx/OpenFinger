from pathlib import Path

CTL = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control"

(CTL / "ImuSetupDialog.xaml").write_text('''<Window x:Class="OpenFinger.Control.ImuSetupDialog"
        xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="准备刷写 IMU 固件"
        Width="600"
        SizeToContent="Height"
        WindowStartupLocation="CenterOwner"
        ResizeMode="NoResize"
        Background="{DynamicResource BrushBg}"
        Foreground="{DynamicResource BrushText}"
        TextOptions.TextFormattingMode="Display"
        TextOptions.TextRenderingMode="ClearType"
        TextOptions.TextHintingMode="Fixed">
    <Grid Margin="24" RenderOptions.ClearTypeHint="Enabled">
        <StackPanel>
            <TextBlock Text="准备刷写 IMU 固件" FontSize="24" FontWeight="Bold" Foreground="{DynamicResource BrushText}" />
            <TextBlock Text="IMU 固件只处理 BMI160 姿态，不含电位器、摇杆、按键和马达配置。"
                       Foreground="{DynamicResource BrushSubText}"
                       FontSize="13"
                       Margin="0,6,0,18"
                       TextWrapping="Wrap" />

            <Border Style="{StaticResource CardBorderStyle}" Margin="0,0,0,16">
                <StackPanel>
                    <TextBlock Text="本次刷写" Style="{StaticResource SectionTitleStyle}" Margin="0,0,0,14" />

                    <TextBlock Text="固件" Style="{StaticResource InputLabelStyle}" />
                    <TextBlock x:Name="PackageTextBlock" Text="-" FontSize="15" Foreground="{DynamicResource BrushText}" Margin="0,0,0,12" TextWrapping="Wrap" />

                    <TextBlock Text="串口" Style="{StaticResource InputLabelStyle}" />
                    <TextBlock x:Name="PortTextBlock" Text="-" FontSize="15" Foreground="{DynamicResource BrushText}" />
                </StackPanel>
            </Border>

            <Border Style="{StaticResource CardBorderStyle}" Margin="0,0,0,16">
                <StackPanel>
                    <TextBlock Text="总线" Style="{StaticResource SectionTitleStyle}" Margin="0,0,0,14" />

                    <Grid Margin="0,0,0,12">
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="*" />
                            <ColumnDefinition Width="16" />
                            <ColumnDefinition Width="*" />
                        </Grid.ColumnDefinitions>

                        <StackPanel Grid.Column="0">
                            <TextBlock Text="SDA GPIO" Style="{StaticResource InputLabelStyle}" />
                            <ComboBox x:Name="SdaComboBox" Style="{StaticResource SelectInputStyle}" />
                        </StackPanel>

                        <StackPanel Grid.Column="2">
                            <TextBlock Text="SCL GPIO" Style="{StaticResource InputLabelStyle}" />
                            <ComboBox x:Name="SclComboBox" Style="{StaticResource SelectInputStyle}" />
                        </StackPanel>
                    </Grid>

                    <Grid>
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="*" />
                            <ColumnDefinition Width="16" />
                            <ColumnDefinition Width="*" />
                        </Grid.ColumnDefinitions>

                        <StackPanel Grid.Column="0">
                            <TextBlock Text="上报频率" Style="{StaticResource InputLabelStyle}" />
                            <ComboBox x:Name="RateComboBox" Style="{StaticResource SelectInputStyle}" />
                        </StackPanel>

                        <StackPanel Grid.Column="2">
                            <TextBlock Text="轴向映射" Style="{StaticResource InputLabelStyle}" />
                            <ComboBox x:Name="AxisMapComboBox" Style="{StaticResource SelectInputStyle}" />
                        </StackPanel>
                    </Grid>
                </StackPanel>
            </Border>

            <Border Style="{StaticResource CardBorderStyle}">
                <StackPanel>
                    <TextBlock Text="IMU 分布（TCA9548A 通道）" Style="{StaticResource SectionTitleStyle}" Margin="0,0,0,14" />

                    <Grid Margin="0,0,0,12">
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="96" />
                            <ColumnDefinition Width="*" />
                            <ColumnDefinition Width="16" />
                            <ColumnDefinition Width="*" />
                        </Grid.ColumnDefinitions>

                        <TextBlock Grid.Column="1" Text="通道" Foreground="{DynamicResource BrushSubText}" FontSize="12" Margin="0,0,0,8" />
                        <TextBlock Grid.Column="3" Text="通道" Foreground="{DynamicResource BrushSubText}" FontSize="12" Margin="0,0,0,8" />

                        <Grid Grid.ColumnSpan="4" Grid.RowSpan="1">
                            <Grid.RowDefinitions>
                                <RowDefinition Height="Auto" />
                                <RowDefinition Height="Auto" />
                                <RowDefinition Height="Auto" />
                            </Grid.RowDefinitions>
                        </Grid>

                        <TextBlock Grid.Row="1" Grid.Column="0" Text="手背" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ComboBox x:Name="HandComboBox" Grid.Row="1" Grid.Column="1" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />

                        <TextBlock Grid.Row="1" Grid.Column="2" Text="拇指" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" Margin="16,0,0,10" />
                        <ComboBox x:Name="ThumbComboBox" Grid.Row="1" Grid.Column="3" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />
                    </Grid>

                    <TextBlock Text="每颗 BMI160 挂在 TCA9548A 的一个通道上；没有多路复用器时只有手背那一路可用。"
                               Foreground="{DynamicResource BrushSubText}"
                               FontSize="12.5"
                               TextWrapping="Wrap" />
                </StackPanel>
            </Border>

            <StackPanel Orientation="Horizontal" HorizontalAlignment="Right" Margin="0,18,0,0">
                <Button Style="{StaticResource SecondaryButtonStyle}" Content="取消" MinWidth="96" Height="36" Margin="0,0,10,0" IsCancel="True" Click="OnCancelClick" />
                <Button Style="{StaticResource PrimaryButtonStyle}" Content="开始刷写" MinWidth="112" Height="36" IsDefault="True" Click="OnConfirmClick" />
            </StackPanel>
        </StackPanel>
    </Grid>
</Window>
''', encoding="utf-8")
print("rewritten: ImuSetupDialog.xaml (draft)")
