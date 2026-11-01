from pathlib import Path

p = Path(__file__).resolve().parents[1] / "src" / "OpenFinger.Control" / "MainWindow.Backend.cs"
t = p.read_text(encoding="utf-8")

old = 'return $"{operationName}失败: 设备已经刷入，但重启后暂时没有回固件状态。常见原因是串口刚恢复、板子还在重新上电，或者这块板子的运行配置让它短暂失联。现在程序已经会自动重试；如果仍失败，把这次完整日志再发我。";'
new = (
    'return $"{operationName}：固件已写入成功，但重启后没有读回设备状态。'
    '最可能的原因是刷写会清空设备保存的 Wi-Fi 配置，设备因此暂时离线；'
    '这不是固件写入失败，重新配网（或在设备页写入 Wi-Fi）让设备恢复在线即可。";'
)
if t.count(old) != 1:
    raise SystemExit(f"anchor count={t.count(old)}")
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("message patched")
