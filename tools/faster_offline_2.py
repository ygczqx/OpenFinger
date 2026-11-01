"""Shorten the stacked freshness windows so a power-off shows as offline in a few seconds."""
from pathlib import Path

p = Path(__file__).resolve().parents[1] / "src" / "OpenFinger.Control" / "MainWindow.Backend.cs"
t = p.read_text(encoding="utf-8")

reps = [
    # device list refresh cadence
    ("    private static readonly TimeSpan DeviceRefreshInterval = TimeSpan.FromSeconds(3);",
     "    private static readonly TimeSpan DeviceRefreshInterval = TimeSpan.FromMilliseconds(1500);"),
    # runtime freshness used for "active" heuristics
    ("    private static readonly TimeSpan RuntimePresentFreshFor = TimeSpan.FromSeconds(5);",
     "    private static readonly TimeSpan RuntimePresentFreshFor = TimeSpan.FromSeconds(2);"),
    # UDP liveness window
    ("        return !string.IsNullOrWhiteSpace(ip)\n"
     "            && _udpSeenByIp.TryGetValue(ip, out var lastSeen)\n"
     "            && (DateTime.UtcNow - lastSeen) <= TimeSpan.FromSeconds(3);",
     "        return !string.IsNullOrWhiteSpace(ip)\n"
     "            && _udpSeenByIp.TryGetValue(ip, out var lastSeen)\n"
     "            && (DateTime.UtcNow - lastSeen) <= TimeSpan.FromMilliseconds(1500);"),
]
for old, new in reps:
    if t.count(old) != 1:
        raise SystemExit(f"anchor count={t.count(old)}: {old[:70]!r}")
    t = t.replace(old, new, 1)

p.write_text(t, encoding="utf-8")
print("freshness windows shortened")
