from pathlib import Path
p = Path("src/OpenFinger.Driver/driver/SkeletonPoseBuilder.cpp")
t = p.read_text(encoding="utf-8")

old = "void MirrorForRightHand(vr::VRBoneTransform_t* wrist_transform)"
new = '''void MirrorBoneForRightHand(vr::VRBoneTransform_t* bone)
{
    bone->position.v[0] *= -1.0f;
    bone->orientation.y *= -1.0f;
    bone->orientation.z *= -1.0f;
}

void MirrorForRightHand(vr::VRBoneTransform_t* wrist_transform)'''
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: 补回 MirrorBoneForRightHand")
