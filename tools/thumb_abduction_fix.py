from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")
old = '''    hand->thumb.metacarpal.swing.v[1] = static_cast<float>(DegToRad(40.0));
'''
new = '''    // 符号约定与四指一致：正值朝食指方向（虎口闭合），负值向外张开。
    // 原来给 +40° 等于把虎口夹紧，所以拇指一直打不开。
    hand->thumb.metacarpal.swing.v[1] = static_cast<float>(DegToRad(-35.0));
'''
if t.count(old) != 1:
    raise SystemExit("anchor count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: thumb abduction +40 -> -35")
