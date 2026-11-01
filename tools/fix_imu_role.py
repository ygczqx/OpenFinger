from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 解析当前设备配置的是哪只手（不再写死 right）
rep('''    private bool HasFreshImuPose()''',
'''    /// <summary>当前设备在设置里配置的是哪只手（left / right）。IMU 数据跟着这只手走。</summary>
    private string ResolveImuHandSide()
    {
        var role = _vm.SelectedDevice?.Role;
        if (string.IsNullOrWhiteSpace(role) && _vm.Devices.Count > 0)
        {
            role = _vm.Devices[0].Role;
        }

        if (string.IsNullOrWhiteSpace(role))
        {
            role = _config.Devices.FirstOrDefault()?.SavedRole;
        }

        role = (role ?? string.Empty).Trim().ToLowerInvariant();
        return role == "left" ? "left" : "right";
    }

    private bool HasFreshImuPose()''',
    "ResolveImuHandSide")

# 2) 在场判定：哪只手配了 IMU 就算在场
rep('''        if (string.Equals(side, "right", StringComparison.OrdinalIgnoreCase) && HasFreshImuPose())''',
'''        if (string.Equals(side, ResolveImuHandSide(), StringComparison.OrdinalIgnoreCase) && HasFreshImuPose())''',
    "在场判定按角色")

# 3) splay 发给配置的那只手
rep('''        _runtimePublisher?.UpdateHand("right", rightPresent, rightStale, rightBends, _imuSplay);''',
'''        var imuSide = ResolveImuHandSide();
        _runtimePublisher?.UpdateHand(
            "left",
            leftPresent,
            leftStale,
            leftBends,
            string.Equals(imuSide, "left", StringComparison.OrdinalIgnoreCase) ? _imuSplay : null);
        _runtimePublisher?.UpdateHand("right", rightPresent, rightStale, rightBends,
            string.Equals(imuSide, "right", StringComparison.OrdinalIgnoreCase) ? _imuSplay : null);''',
    "splay 按角色分发")

p.write_text(t, encoding="utf-8")
print("done")
