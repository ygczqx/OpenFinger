from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 1) 弯曲函数带 side：右手是镜像手，绕同一轴旋转方向相反 → 取反
rep('''void ApplyThumbBend(HandSimHand* hand, float bend)
{
    bend = std::clamp(bend, 0.0f, 1.0f);
    hand->thumb.metacarpal.swing.v[0] += static_cast<float>(DegToRad(bend * 10.0f));
    hand->thumb.proximal.swing.v[0] += static_cast<float>(DegToRad(bend * 40.0f));
    hand->thumb.distal.rotation += DegToRad(bend * 55.0f);
}

void ApplyFingerBend(HandSimFinger* finger, float bend, double proximal_deg, double intermediate_deg, double distal_deg)
{
    bend = std::clamp(bend, 0.0f, 1.0f);
    finger->metacarpal.swing.v[0] += static_cast<float>(DegToRad(bend * 5.0f));
    finger->proximal.swing.v[0] += static_cast<float>(DegToRad(bend * proximal_deg));
    finger->intermediate.rotation += DegToRad(bend * intermediate_deg);
    finger->distal.rotation += DegToRad(bend * distal_deg);
}''',
'''void ApplyThumbBend(HandSimHand* hand, float bend, HandSide side)
{
    bend = std::clamp(bend, 0.0f, 1.0f);
    // 右手是镜像手：绕同一个轴，弯曲方向相反
    const float sign = (side == HandSide::Right) ? -1.0f : 1.0f;
    hand->thumb.metacarpal.swing.v[0] += static_cast<float>(DegToRad(sign * bend * 10.0f));
    hand->thumb.proximal.swing.v[0] += static_cast<float>(DegToRad(sign * bend * 40.0f));
    hand->thumb.distal.rotation += DegToRad(sign * bend * 55.0f);
}

void ApplyFingerBend(HandSimFinger* finger, float bend, double proximal_deg, double intermediate_deg, double distal_deg, HandSide side)
{
    bend = std::clamp(bend, 0.0f, 1.0f);
    const float sign = (side == HandSide::Right) ? -1.0f : 1.0f;
    finger->metacarpal.swing.v[0] += static_cast<float>(DegToRad(sign * bend * 5.0f));
    finger->proximal.swing.v[0] += static_cast<float>(DegToRad(sign * bend * proximal_deg));
    finger->intermediate.rotation += DegToRad(sign * bend * intermediate_deg);
    finger->distal.rotation += DegToRad(sign * bend * distal_deg);
}''',
    "弯曲函数带 side")

# 2) 调用处传 side
rep('''    ApplyThumbBend(&hand, bends[0]);
    ApplyFingerBend(&hand.fingers[0], bends[1], 70.0, 90.0, 60.0);
    ApplyFingerBend(&hand.fingers[1], bends[2], 75.0, 95.0, 65.0);
    ApplyFingerBend(&hand.fingers[2], bends[3], 78.0, 95.0, 65.0);
    ApplyFingerBend(&hand.fingers[3], bends[4], 82.0, 98.0, 70.0);''',
'''    ApplyThumbBend(&hand, bends[0], side);
    ApplyFingerBend(&hand.fingers[0], bends[1], 70.0, 90.0, 60.0, side);
    ApplyFingerBend(&hand.fingers[1], bends[2], 75.0, 95.0, 65.0, side);
    ApplyFingerBend(&hand.fingers[2], bends[3], 78.0, 95.0, 65.0, side);
    ApplyFingerBend(&hand.fingers[3], bends[4], 82.0, 98.0, 70.0, side);''',
    "调用处传 side")

p.write_text(t, encoding="utf-8")
print("done")
