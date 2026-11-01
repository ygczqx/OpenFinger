from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)

# 弯曲：swing.v[0] → swing.v[1]
rep('''    hand->thumb.metacarpal.swing.v[0] += static_cast<float>(DegToRad(sign * bend * 10.0f));
    hand->thumb.proximal.swing.v[0] += static_cast<float>(DegToRad(sign * bend * 40.0f));''',
'''    hand->thumb.metacarpal.swing.v[1] += static_cast<float>(DegToRad(sign * bend * 10.0f));
    hand->thumb.proximal.swing.v[1] += static_cast<float>(DegToRad(sign * bend * 40.0f));''',
    "拇指弯曲换轴")

rep('''    finger->metacarpal.swing.v[0] += static_cast<float>(DegToRad(sign * bend * 5.0f));
    finger->proximal.swing.v[0] += static_cast<float>(DegToRad(sign * bend * proximal_deg));''',
'''    finger->metacarpal.swing.v[1] += static_cast<float>(DegToRad(sign * bend * 5.0f));
    finger->proximal.swing.v[1] += static_cast<float>(DegToRad(sign * bend * proximal_deg));''',
    "四指弯曲换轴")

# 张开：swing.v[1] → swing.v[0]
rep('''    hand->thumb.metacarpal.swing.v[1] += static_cast<float>(DegToRad(mirror * thumb * kSplayMaxDegrees));
    hand->thumb.proximal.swing.v[1] += static_cast<float>(DegToRad(mirror * thumb * kSplayMaxDegrees * 0.5f));''',
'''    hand->thumb.metacarpal.swing.v[0] += static_cast<float>(DegToRad(mirror * thumb * kSplayMaxDegrees));
    hand->thumb.proximal.swing.v[0] += static_cast<float>(DegToRad(mirror * thumb * kSplayMaxDegrees * 0.5f));''',
    "拇指张开换轴")

rep('''        hand->fingers[index].metacarpal.swing.v[1] += static_cast<float>(DegToRad(mirror * splay * kSplayMaxDegrees));
        hand->fingers[index].proximal.swing.v[1] += static_cast<float>(DegToRad(mirror * splay * kSplayMaxDegrees * 0.5f));''',
'''        hand->fingers[index].metacarpal.swing.v[0] += static_cast<float>(DegToRad(mirror * splay * kSplayMaxDegrees));
        hand->fingers[index].proximal.swing.v[0] += static_cast<float>(DegToRad(mirror * splay * kSplayMaxDegrees * 0.5f));''',
    "四指张开换轴")

p.write_text(t, encoding="utf-8")
print("done")
