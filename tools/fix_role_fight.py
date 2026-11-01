from pathlib import Path

# ---- GUI：把发布挂到 33ms 的 UI 定时器上，保证驱动总有新鲜帧 ----
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

rep('''    private void FlushRuntimeUi()
    {''',
'''    private void FlushRuntimeUi()
    {
        // 固定节奏给驱动推送运行时帧：驱动侧只认 180ms 内的新帧，
        // 之前只在数据到达时发（2~3 帧/秒），手部角色就会反复被抢回/释放。
        PublishRuntimeFrame();
''',
    "33ms 定时发布")

p.write_text(t, encoding="utf-8")

# ---- 驱动：放宽帧龄窗口，避免偶发掉帧就丢角色 ----
d = Path("src/OpenFinger.Driver/driver/OpenFingerHandDevice.cpp")
t = d.read_text(encoding="utf-8")
old = "constexpr std::uint64_t kRuntimePresenceHoldMs = 180;"
new = "constexpr std::uint64_t kRuntimePresenceHoldMs = 600;   // 允许 GUI 偶发卡顿，避免角色反复释放"
if t.count(old) != 1:
    raise SystemExit("hold count=" + str(t.count(old)))
d.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: 驱动帧龄窗口 600ms")
