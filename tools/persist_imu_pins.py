from pathlib import Path

# 1) 配置模型加字段
cm = Path("src/OpenFinger.Control/Core/ConfigModels.cs")
t = cm.read_text(encoding="utf-8")
old = "    public int HapticPulseMs { get; set; } = -1;\n}"
new = '''    public int HapticPulseMs { get; set; } = -1;

    // IMU 固件参数（六颗 BMI160 各自的 I2C 引脚，逗号分隔，-1 = 不使用）
    public string ImuSdaList { get; set; } = "-1,-1,-1,-1,-1,-1";
    public string ImuSclList { get; set; } = "-1,-1,-1,-1,-1,-1";
    public int ImuHz { get; set; } = 50;
    public string ImuMap { get; set; } = "x,y,z";
}'''
if t.count(old) != 1:
    raise SystemExit("config anchor count=" + str(t.count(old)))
t = t.replace(old, new, 1)
cm.write_text(t, encoding="utf-8")
print("patched: ConfigModels IMU 字段")

# 2) 后端：加载 + 保存
b = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = b.read_text(encoding="utf-8")

old = "        _vm.FirmwareBatteryChargePin = _config.Firmware.BatteryChargePin;\n        RefreshFirmwareTargetOptions(normalizeSelection: true);"
new = '''        _vm.FirmwareBatteryChargePin = _config.Firmware.BatteryChargePin;
        _vm.FirmwareImuSdaList = string.IsNullOrWhiteSpace(_config.Firmware.ImuSdaList) ? "-1,-1,-1,-1,-1,-1" : _config.Firmware.ImuSdaList;
        _vm.FirmwareImuSclList = string.IsNullOrWhiteSpace(_config.Firmware.ImuSclList) ? "-1,-1,-1,-1,-1,-1" : _config.Firmware.ImuSclList;
        _vm.FirmwareImuHz = _config.Firmware.ImuHz is 50 or 100 or 200 ? _config.Firmware.ImuHz : 50;
        _vm.FirmwareImuMap = string.IsNullOrWhiteSpace(_config.Firmware.ImuMap) ? "x,y,z" : _config.Firmware.ImuMap;
        RefreshFirmwareTargetOptions(normalizeSelection: true);'''
if t.count(old) != 1:
    raise SystemExit("load anchor count=" + str(t.count(old)))
t = t.replace(old, new, 1)

old2 = "            _vm.FirmwareImuMap = imuDialog.ImuMap;"
new2 = '''            _vm.FirmwareImuMap = imuDialog.ImuMap;

            // 立即落盘，下次打开对话框还在（否则每次默认"不使用"）
            _config.Firmware.ImuSdaList = _vm.FirmwareImuSdaList;
            _config.Firmware.ImuSclList = _vm.FirmwareImuSclList;
            _config.Firmware.ImuHz = _vm.FirmwareImuHz;
            _config.Firmware.ImuMap = _vm.FirmwareImuMap;
            _configStore.Save(_config);'''
if t.count(old2) != 1:
    raise SystemExit("save anchor count=" + str(t.count(old2)))
t = t.replace(old2, new2, 1)
b.write_text(t, encoding="utf-8")
print("patched: Backend 加载/保存 IMU 配置")
