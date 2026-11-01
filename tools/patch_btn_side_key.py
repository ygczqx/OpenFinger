"""Make the physical-button state keyed by hand side instead of by source IP."""
from pathlib import Path

p = Path(__file__).resolve().parents[1] / "src" / "OpenFinger.Control" / "MainWindow.Backend.cs"
t = p.read_text(encoding="utf-8")


def patch(old: str, new: str, label: str) -> None:
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 1) store by side, after side is resolved
patch(
    "        _physicalButtonFlags[sourceIp] = buttonFlags;\n"
    "        var nowUtc = DateTime.UtcNow;\n"
    "        var side = ResolveSideForSourceIp(sourceIp);\n",
    "        var nowUtc = DateTime.UtcNow;\n"
    "        var side = ResolveSideForSourceIp(sourceIp);\n"
    "        // 按左右手存，避免依赖设备 IP 字段是否就绪。\n"
    "        _physicalButtonFlags[side] = buttonFlags;\n",
    "store-by-side",
)

# 2) lookup by side
patch(
    "        return _physicalButtonFlags.TryGetValue(device.StaIp ?? string.Empty, out var flags) ? flags : 0;\n",
    "        return _physicalButtonFlags.TryGetValue(side, out var flags) ? flags : 0;\n",
    "lookup-by-side",
)

p.write_text(t, encoding="utf-8")
print("done")
