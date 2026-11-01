from pathlib import Path

CTL = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control"
dr = CTL / "Core" / "DiscoveryRuntime.cs"
t = dr.read_text(encoding="utf-8")

# 1) 分发处：改成解析所有条目，逐颗触发
old = '''            if (TryParseQuatPacket(text, out var qSeq, out var qMs, out var qChannel, out var qw, out var qx, out var qy, out var qz))
            {
                QuatReceived?.Invoke(sourceIp, qSeq, qMs, qChannel, qw, qx, qy, qz);
                continue;
            }'''
new = '''            if (TryParseQuatPackets(text, out var qSeq2, out var qMs2, out var quats) && quats.Count > 0)
            {
                foreach (var item in quats)
                {
                    QuatReceived?.Invoke(sourceIp, qSeq2, qMs2, item.Channel, item.W, item.X, item.Y, item.Z);
                }
                continue;
            }'''
if t.count(old) != 1:
    raise SystemExit("dispatch count=" + str(t.count(old)))
t = t.replace(old, new, 1)

# 2) 新解析器（支持多颗），放在旧解析器前面
anchor = "    private static bool TryParseQuatFrameCount(string text, out int sensorCount)"
if t.count(anchor) != 1:
    raise SystemExit("anchor count=" + str(t.count(anchor)))

parser = '''    /// <summary>解析 OFQ 里的所有四元数条目：OFQ,seq,ms,n, ch,qw,qx,qy,qz, ch,qw,qx,qy,qz, ...</summary>
    private static bool TryParseQuatPackets(
        string text,
        out uint seq,
        out uint millis,
        out System.Collections.Generic.List<(int Channel, double W, double X, double Y, double Z)> quats)
    {
        seq = 0;
        millis = 0;
        quats = new System.Collections.Generic.List<(int, double, double, double, double)>();

        var line = text.Trim();
        if (!line.StartsWith("OFQ,", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var parts = line.Split(',', StringSplitOptions.None);
        if (parts.Length < 4)
        {
            return false;
        }

        uint.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out seq);
        uint.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out millis);

        // 从第 4 个字段开始，每 5 个字段是一颗：ch,qw,qx,qy,qz
        for (var index = 4; index + 4 < parts.Length; index += 5)
        {
            if (!int.TryParse(parts[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out var channel))
            {
                break;
            }

            if (!double.TryParse(parts[index + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var w) ||
                !double.TryParse(parts[index + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ||
                !double.TryParse(parts[index + 3], NumberStyles.Float, CultureInfo.InvariantCulture, out var y) ||
                !double.TryParse(parts[index + 4], NumberStyles.Float, CultureInfo.InvariantCulture, out var z))
            {
                break;
            }

            quats.Add((channel, w, x, y, z));
        }

        return true;
    }

'''
t = t.replace(anchor, parser + anchor, 1)
dr.write_text(t, encoding="utf-8")
print("patched: OFQ 支持多颗解析")
