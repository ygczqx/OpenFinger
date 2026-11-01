from pathlib import Path

# 1) VM 默认改为全部"不使用"
vm = Path("src/OpenFinger.Control/Core/ViewModels.cs")
t = vm.read_text(encoding="utf-8")
old = '''    public string FirmwareImuSdaList { get; set; } = "1,3,5,7,9,11";
    public string FirmwareImuSclList { get; set; } = "2,4,6,8,10,12";'''
new = '''    public string FirmwareImuSdaList { get; set; } = "-1,-1,-1,-1,-1,-1";
    public string FirmwareImuSclList { get; set; } = "-1,-1,-1,-1,-1,-1";'''
if t.count(old) != 1:
    raise SystemExit("vm count=" + str(t.count(old)))
t = t.replace(old, new, 1)
vm.write_text(t, encoding="utf-8")
print("patched: VM 引脚列表默认 不使用")

# 2) 对话框回退值也改成 -1
cs = Path("src/OpenFinger.Control/ImuSetupDialog.xaml.cs")
t = cs.read_text(encoding="utf-8")
old = '''        var sdaList = ParseList(vm.FirmwareImuSdaList, new[] { 1, 3, 5, 7, 9, 11 });
        var sclList = ParseList(vm.FirmwareImuSclList, new[] { 2, 4, 6, 8, 10, 12 });'''
new = '''        var sdaList = ParseList(vm.FirmwareImuSdaList, new[] { -1, -1, -1, -1, -1, -1 });
        var sclList = ParseList(vm.FirmwareImuSclList, new[] { -1, -1, -1, -1, -1, -1 });'''
if t.count(old) != 1:
    raise SystemExit("cs count=" + str(t.count(old)))
t = t.replace(old, new, 1)
cs.write_text(t, encoding="utf-8")
print("patched: 对话框回退值 -1")
