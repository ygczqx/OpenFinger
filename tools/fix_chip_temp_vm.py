from pathlib import Path
p = Path("src/OpenFinger.Control/Core/ViewModels.cs")
t = p.read_text(encoding="utf-8")
old = "    public string ChipTempText { get => _chipTempText; set => SetProperty(ref _chipTempText, value); }"
new = '''    public string ChipTempText { get => _chipTempText; set => SetProperty(ref _chipTempText, value); }

    public int ChipTempC { get; set; } = int.MinValue;'''
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: DeviceVm.ChipTempC")
