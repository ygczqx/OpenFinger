"""Stage 2b: wire the three button pins from the dialog through the view model into FirmwareConfig."""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CTL = ROOT / "src" / "OpenFinger.Control"


def patch(path: Path, anchor: str, replacement: str, label: str) -> None:
    text = path.read_text(encoding="utf-8")
    if text.count(anchor) != 1:
        raise SystemExit(f"[{label}] anchor count={text.count(anchor)} (want 1)")
    path.write_text(text.replace(anchor, replacement, 1), encoding="utf-8")
    print("patched:", label)


# 1) view model properties (plain auto-properties are enough: they are not bound to UI)
patch(
    CTL / "Core" / "ViewModels.cs",
    "    public int FirmwareBatteryChargePin { get => _firmwareBatteryChargePin; set => SetProperty(ref _firmwareBatteryChargePin, value); }\n",
    "    public int FirmwareBatteryChargePin { get => _firmwareBatteryChargePin; set => SetProperty(ref _firmwareBatteryChargePin, value); }\n"
    "    // 三个独立按键：-1 = 不使用按键。\n"
    "    public int FirmwareButtonSystemPin { get; set; } = -1;\n"
    "    public int FirmwareButtonAPin { get; set; } = -1;\n"
    "    public int FirmwareButtonBPin { get; set; } = -1;\n",
    "vm-properties",
)

# 2) dialog result -> view model
patch(
    CTL / "MainWindow.Backend.cs",
    "            _vm.FirmwareBatteryChargePin = dialog.BatteryChargePin;\n",
    "            _vm.FirmwareBatteryChargePin = dialog.BatteryChargePin;\n"
    "            _vm.FirmwareButtonSystemPin = dialog.ButtonSystemPin;\n"
    "            _vm.FirmwareButtonAPin = dialog.ButtonAPin;\n"
    "            _vm.FirmwareButtonBPin = dialog.ButtonBPin;\n",
    "dialog-to-vm",
)

# 3) view model -> FirmwareConfig used by the flashing command
patch(
    CTL / "MainWindow.Backend.cs",
    "            BatteryAdcPin = _vm.FirmwareBatteryAdcPin,\n            BatteryChargePin = _vm.FirmwareBatteryChargePin\n        };\n",
    "            BatteryAdcPin = _vm.FirmwareBatteryAdcPin,\n"
    "            BatteryChargePin = _vm.FirmwareBatteryChargePin,\n"
    "            ButtonSystemPin = _vm.FirmwareButtonSystemPin,\n"
    "            ButtonAPin = _vm.FirmwareButtonAPin,\n"
    "            ButtonBPin = _vm.FirmwareButtonBPin\n"
    "        };\n",
    "vm-to-config",
)
