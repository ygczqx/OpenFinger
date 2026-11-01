from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

new_chain = '''        // 近节 / 中节 / 远节：全部由父骨骼累乘单轴弯曲，避免第三关节出现扭转
        const vr::HmdQuaternion_t metacarpal_q = ToDoubleQuaternion(out_transforms[start + 0].orientation);

        const double proximal_angle = hand.fingers[finger].proximal.swing.v[1];
        ComputeChainBone(metacarpal_q, proximal_angle, g_bendAxisProximal,
                         kFingerJointLengths[finger + 1][1], &out_transforms[start + 1]);

        const vr::HmdQuaternion_t proximal_q = ToDoubleQuaternion(out_transforms[start + 1].orientation);
        ComputeChainBone(proximal_q, hand.fingers[finger].intermediate.rotation, g_bendAxisIntermediate,
                         kFingerJointLengths[finger + 1][2], &out_transforms[start + 2]);

        const vr::HmdQuaternion_t intermediate_q = ToDoubleQuaternion(out_transforms[start + 2].orientation);
        ComputeChainBone(intermediate_q, hand.fingers[finger].distal.rotation, g_bendAxisDistal,
                         kFingerJointLengths[finger + 1][3], &out_transforms[start + 3]);

        const vr::HmdQuaternion_t distal_q = ToDoubleQuaternion(out_transforms[start + 3].orientation);
        ComputeChainBone(distal_q, 0.0, g_bendAxisDistal,
                         kFingerJointLengths[finger + 1][4], &out_transforms[start + 4]);'''

old_chain = '''        ComputeBoneTransform(
            HmdQuaternionFromSwingTwist(hand.fingers[finger].proximal.swing, hand.fingers[finger].proximal.twist),
            kFingerJointLengths[finger + 1][1],
            &out_transforms[start + 1]);
        ComputeBoneTransform(
            HmdQuaternionFromEulerAngles(hand.fingers[finger].intermediate.rotation, 0.0, 0.0),
            kFingerJointLengths[finger + 1][2],
            &out_transforms[start + 2]);
        ComputeBoneTransform(
            HmdQuaternionFromEulerAngles(hand.fingers[finger].distal.rotation, 0.0, 0.0),
            kFingerJointLengths[finger + 1][3],
            &out_transforms[start + 3]);
        ComputeBoneTransform(IdentityQuaternion(), kFingerJointLengths[finger + 1][4], &out_transforms[start + 4]);'''

if t.count(new_chain) != 1:
    raise SystemExit("count=" + str(t.count(new_chain)))
p.write_text(t.replace(new_chain, old_chain, 1), encoding="utf-8")
print("patched: 手指链已恢复为原来的独立构造")
