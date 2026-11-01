from pathlib import Path

CTL = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control"


def patch(path, old, new, label, expect=1):
    t = path.read_text(encoding="utf-8")
    n = t.count(old)
    if n != expect:
        raise SystemExit(f"[{label}] count={n}")
    path.write_text(t.replace(old, new), encoding="utf-8")
    print("patched:", label)


dr = CTL / "Core" / "DiscoveryRuntime.cs"

# 1) HandState 加 Splays
patch(dr, "        public double[] Bends { get; } = new double[5];",
      "        public double[] Bends { get; } = new double[5];\n        public double[] Splays { get; } = new double[5];   // -1..1，无数据时全 0",
      "HandState.Splays")

# 2) UpdateHand 支持 splays
patch(dr, '''    public void UpdateHand(string side, bool present, bool stale, IReadOnlyList<double> bends)
    {
        lock (_lock)
        {
            var target = SelectHand(side);
            target.Present = present;
            target.Stale = stale;
            for (var i = 0; i < target.Bends.Length; i++)
            {
                target.Bends[i] = i < bends.Count ? bends[i] : 0.0;
            }

            PublishLocked();
        }
    }''',
'''    public void UpdateHand(string side, bool present, bool stale, IReadOnlyList<double> bends, IReadOnlyList<double>? splays = null)
    {
        lock (_lock)
        {
            var target = SelectHand(side);
            target.Present = present;
            target.Stale = stale;
            for (var i = 0; i < target.Bends.Length; i++)
            {
                target.Bends[i] = i < bends.Count ? bends[i] : 0.0;
            }

            if (splays is not null)
            {
                for (var i = 0; i < target.Splays.Length; i++)
                {
                    target.Splays[i] = i < splays.Count ? splays[i] : 0.0;
                }
            }

            PublishLocked();
        }
    }''',
      "UpdateHand splays")

# 3) 序列化：追加可选 S 块
patch(dr, '''        if (HasPoseOffset(left.PoseOffset) || HasPoseOffset(right.PoseOffset))
        {
            AppendPoseOffset(parts, left.PoseOffset);
            AppendPoseOffset(parts, right.PoseOffset);
        }

        return string.Join(',', parts);''',
'''        if (HasPoseOffset(left.PoseOffset) || HasPoseOffset(right.PoseOffset))
        {
            AppendPoseOffset(parts, left.PoseOffset);
            AppendPoseOffset(parts, right.PoseOffset);
        }

        // 张开（splay）：有非零值才追加，保持旧格式兼容
        if (HasSplay(left.Splays) || HasSplay(right.Splays))
        {
            parts.Add("S");
            AppendSplays(parts, left.Splays);
            AppendSplays(parts, right.Splays);
        }

        return string.Join(',', parts);''',
      "Serialize splay 块")

patch(dr, '''    private static void AppendFingerBends(List<string> parts, IReadOnlyList<double> bends)''',
'''    private static bool HasSplay(IReadOnlyList<double> splays)
    {
        for (var i = 0; i < splays.Count; i++)
        {
            if (Math.Abs(splays[i]) > 1e-6)
            {
                return true;
            }
        }

        return false;
    }

    private static void AppendSplays(List<string> parts, IReadOnlyList<double> splays)
    {
        for (var i = 0; i < 5; i++)
        {
            var value = i < splays.Count ? splays[i] : 0.0;
            parts.Add(value.ToString("0.0000", CultureInfo.InvariantCulture));
        }
    }

    private static void AppendFingerBends(List<string> parts, IReadOnlyList<double> bends)''',
      "AppendSplays")

print("DiscoveryRuntime 完成")
