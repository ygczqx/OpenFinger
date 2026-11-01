from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

old = '''    // 拇指掌骨：v[0] 是屈曲（curl），v[1] 是外张（abduct），twist 是绕自身轴旋转。
    // 原来 v[0] 给了 10°，等于"静止时拇指根就有一点弯"，VRChat 里就会显得拇指没完全张开。
    // 这里归零屈曲，只保留外张与扭转，让静止姿态真正"平展"。
    hand->thumb.metacarpal.swing.v[0] = 0.0f;
    // 符号约定与四指一致：正值朝食指方向（虎口闭合），负值向外张开。
    // 原来给 +40° 等于把虎口夹紧，所以拇指一直打不开。
    hand->thumb.metacarpal.swing.v[1] = static_cast<float>(DegToRad(-35.0));
    hand->thumb.metacarpal.twist = DegToRad(70.0);
'''
new = '''    hand->thumb.metacarpal.swing.v[0] = static_cast<float>(DegToRad(10.0));
    hand->thumb.metacarpal.swing.v[1] = static_cast<float>(DegToRad(40.0));
    hand->thumb.metacarpal.twist = DegToRad(70.0);
'''
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("reverted: 拇指掌骨参数回到 20:35 之前的状态")
