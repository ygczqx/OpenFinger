from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) IMU 有姿态数据也算"手在场"
rep('''    private bool ResolveRuntimeHandPresent(string side, RuntimeSideCache cache)
    {
        if (!cache.TrackingEnabled)''',
'''    /// <summary>IMU 固件不发 OFADC 包，只能靠四元数判断手是否在场。</summary>
    private bool HasFreshImuPose()
    {
        return _quatSeen[0] && (DateTime.UtcNow - _quatUpdatedUtc[0]).TotalSeconds <= 2.0;
    }

    private bool ResolveRuntimeHandPresent(string side, RuntimeSideCache cache)
    {
        // IMU 模式：手背有姿态数据就认为这只手在线（否则永远注册不上 SteamVR 设备）
        if (string.Equals(side, "right", StringComparison.OrdinalIgnoreCase) && HasFreshImuPose())
        {
            return true;
        }

        if (!cache.TrackingEnabled)''',
    "在场判定加 IMU")

# 2) 有姿态就不算 stale
rep('''    private static bool ResolveRuntimeHandStale(RuntimeSideCache cache)
    {
        return cache.LastSeenUtc == DateTime.MinValue
            || (DateTime.UtcNow - cache.LastSeenUtc) > RuntimeStaleAfter;
    }''',
'''    private bool ResolveRuntimeHandStale(RuntimeSideCache cache)
    {
        if (HasFreshImuPose())
        {
            return false;
        }

        return cache.LastSeenUtc == DateTime.MinValue
            || (DateTime.UtcNow - cache.LastSeenUtc) > RuntimeStaleAfter;
    }''',
    "stale 判定加 IMU")

p.write_text(t, encoding="utf-8")
print("done")
