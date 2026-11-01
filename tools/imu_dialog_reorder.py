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
                    <TextBlock Text="IMU 引脚（每颗独占一组 I2C）" Style="{StaticResource SectionTitleStyle}" Margin="0,0,0,14" />

                    <Grid Margin="0,0,0,12">
                        <Grid.ColumnDefinitions>
                            <ColumnDefinition Width="96" />
                            <ColumnDefinition Width="*" />
                            <ColumnDefinition Width="14" />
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

                        <TextBlock Grid.Row="0" Grid.Column="1" Text="SDA" Foreground="{DynamicResource BrushSubText}" FontSize="12" Margin="0,0,0,8" />
                        <TextBlock Grid.Row="0" Grid.Column="3" Text="SCL" Foreground="{DynamicResource BrushSubText}" FontSize="12" Margin="0,0,0,8" />

                        <TextBlock Grid.Row="1" Grid.Column="0" Text="手背" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ComboBox x:Name="HandSdaComboBox" Grid.Row="1" Grid.Column="1" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />
                        <ComboBox x:Name="HandSclComboBox" Grid.Row="1" Grid.Column="3" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />

                        <TextBlock Grid.Row="2" Grid.Column="0" Text="拇指" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ComboBox x:Name="ThumbSdaComboBox" Grid.Row="2" Grid.Column="1" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />
                        <ComboBox x:Name="ThumbSclComboBox" Grid.Row="2" Grid.Column="3" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />

                        <TextBlock Grid.Row="3" Grid.Column="0" Text="食指" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ComboBox x:Name="IndexSdaComboBox" Grid.Row="3" Grid.Column="1" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />
                        <ComboBox x:Name="IndexSclComboBox" Grid.Row="3" Grid.Column="3" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />

                        <TextBlock Grid.Row="4" Grid.Column="0" Text="中指" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ComboBox x:Name="MiddleSdaComboBox" Grid.Row="4" Grid.Column="1" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />
                        <ComboBox x:Name="MiddleSclComboBox" Grid.Row="4" Grid.Column="3" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />

                        <TextBlock Grid.Row="5" Grid.Column="0" Text="无名指" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ComboBox x:Name="RingSdaComboBox" Grid.Row="5" Grid.Column="1" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />
                        <ComboBox x:Name="RingSclComboBox" Grid.Row="5" Grid.Column="3" Style="{StaticResource SelectInputStyle}" Margin="0,0,0,10" />

                        <TextBlock Grid.Row="6" Grid.Column="0" Text="小指" Style="{StaticResource InputLabelStyle}" VerticalAlignment="Center" />
                        <ComboBox x:Name="PinkySdaComboBox" Grid.Row="6" Grid.Column="1" Style="{StaticResource SelectInputStyle}" />
                        <ComboBox x:Name="PinkySclComboBox" Grid.Row="6" Grid.Column="3" Style="{StaticResource SelectInputStyle}" />
                    </Grid>

                    <TextBlock Text="每颗 BMI160 独占一对 GPIO（软件 I2C），不需要多路复用器；选“不使用”表示该位置没有传感器。默认手背 GPIO1/2，五指依次 GPIOn/GPIOn+1。"
                               Foreground="{DynamicResource BrushSubText}"
                               FontSize="12.5"
                               TextWrapping="Wrap" />
                </StackPanel>
            </Border>

            <Border Style="{StaticResource CardBorderStyle}">
                <StackPanel>
                    <TextBlock Text="上报" Style="{StaticResource SectionTitleStyle}" Margin="0,0,0,14" />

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

            <StackPanel Orientation="Horizontal" HorizontalAlignment="Right" Margin="0,18,0,0">
                <Button Style="{StaticResource SecondaryButtonStyle}" Content="取消" MinWidth="96" Height="36" Margin="0,0,10,0" IsCancel="True" Click="OnCancelClick" />
                <Button Style="{StaticResource PrimaryButtonStyle}" Content="开始刷写" MinWidth="112" Height="36" IsDefault="True" Click="OnConfirmClick" />
            </StackPanel>
        </StackPanel>
    </Grid>
</Window>
''', encoding="utf-8")
print("rewritten: ImuSetupDialog.xaml（引脚卡片在前，上报卡片在后，无 SDA/SCL 全局项）")
