from pathlib import Path

# ---------- 驱动：右手 splay 取反（镜像手的横向约定相反） ----------
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

rep('''void ApplySplay(HandSimHand* hand, const std::array<float, kFingerCount>& splays)
{
    if (hand == nullptr)
    {
        return;
    }''',
'''void ApplySplay(HandSimHand* hand, const std::array<float, kFingerCount>& splays, HandSide side)
{
    if (hand == nullptr)
    {
        return;
    }

    // 右手是左手的镜像：横向（swing.v[1]）方向相反，符号要翻
    const float mirror = (side == HandSide::Right) ? -1.0f : 1.0f;''',
    "ApplySplay 加 side")

rep('''    hand->thumb.metacarpal.swing.v[1] += static_cast<float>(DegToRad(thumb * kSplayMaxDegrees));
    hand->thumb.proximal.swing.v[1] += static_cast<float>(DegToRad(thumb * kSplayMaxDegrees * 0.5f));''',
'''    hand->thumb.metacarpal.swing.v[1] += static_cast<float>(DegToRad(mirror * thumb * kSplayMaxDegrees));
    hand->thumb.proximal.swing.v[1] += static_cast<float>(DegToRad(mirror * thumb * kSplayMaxDegrees * 0.5f));''',
    "拇指 splay 取反")

rep('''        hand->fingers[index].metacarpal.swing.v[1] += static_cast<float>(DegToRad(splay * kSplayMaxDegrees));
        hand->fingers[index].proximal.swing.v[1] += static_cast<float>(DegToRad(splay * kSplayMaxDegrees * 0.5f));''',
'''        hand->fingers[index].metacarpal.swing.v[1] += static_cast<float>(DegToRad(mirror * splay * kSplayMaxDegrees));
        hand->fingers[index].proximal.swing.v[1] += static_cast<float>(DegToRad(mirror * splay * kSplayMaxDegrees * 0.5f));''',
    "四指 splay 取反")

rep("    ApplySplay(&hand, splays);", "    ApplySplay(&hand, splays, side);", "调用处传 side")
p.write_text(t, encoding="utf-8")

# ---------- GUI：放缓饱和（45°→60°）+ 饱和时也慢慢拉基线 ----------
b = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
s = b.read_text(encoding="utf-8")

old = '''            if (!_imuSplayBaselineReady[index])
            {
                _imuSplayBaseline[index] = splayRaw;
                _imuSplayBaselineReady[index] = true;
            }
            else if (curl < 12)
            {
                _imuSplayBaseline[index] += (splayRaw - _imuSplayBaseline[index]) * 0.02;
            }

            _imuSplay[index] = Math.Clamp((splayRaw - _imuSplayBaseline[index]) / 45.0, -1.0, 1.0);'''
new = '''            if (!_imuSplayBaselineReady[index])
            {
                _imuSplayBaseline[index] = splayRaw;
                _imuSplayBaselineReady[index] = true;
            }
            else if (curl < 12)
            {
                _imuSplayBaseline[index] += (splayRaw - _imuSplayBaseline[index]) * 0.02;
            }

            // 归一化到 ±60°，不容易打满；万一已经饱和，就用更快的速率把基线拉回
            var normalized = (splayRaw - _imuSplayBaseline[index]) / 60.0;
            if (Math.Abs(normalized) > 0.8)
            {
                _imuSplayBaseline[index] += (splayRaw - _imuSplayBaseline[index]) * 0.05;
                normalized = (splayRaw - _imuSplayBaseline[index]) / 60.0;
            }

            _imuSplay[index] = Math.Clamp(normalized, -1.0, 1.0);'''
if s.count(old) != 1:
    raise SystemExit("gui splay count=" + str(s.count(old)))
b.write_text(s.replace(old, new, 1), encoding="utf-8")
print("patched: GUI 归一化 60° + 饱和自救")
