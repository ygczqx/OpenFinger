#include "driver/SkeletonPoseBuilder.h"
#include "driver/VrMath.h"

#include <cmath>
#include <cstdio>

using namespace openfinger;

static void MirrorBone(const vr::VRBoneTransform_t& in, vr::VRBoneTransform_t* out)
{
    *out = in;
    out->position.v[0] *= -1.0f;
    out->orientation.y *= -1.0f;
    out->orientation.z *= -1.0f;
}

int main()
{
    SkeletonPoseBuilder builder;

    std::array<float, kFingerCount> bends {};
    std::array<float, kFingerCount> splays {};

    vr::VRBoneTransform_t left[SkeletonPoseBuilder::kBoneCount];
    vr::VRBoneTransform_t right[SkeletonPoseBuilder::kBoneCount];
    vr::VRBoneTransform_t right_mirrored[SkeletonPoseBuilder::kBoneCount];

    builder.BuildHand(HandSide::Left, bends, splays, left, left);
    builder.BuildHand(HandSide::Right, bends, splays, right, right);

    for (int i = 0; i < SkeletonPoseBuilder::kBoneCount; ++i)
    {
        MirrorBone(left[i], &right_mirrored[i]);
    }

    std::printf("index  右手(Valve)位置                左手镜像位置                 差\n");
    for (int i = 0; i < SkeletonPoseBuilder::kBoneCount; ++i)
    {
        const auto& a = right[i].position;
        const auto& b = right_mirrored[i].position;
        const double dx = std::fabs(a.v[0] - b.v[0]);
        const double dy = std::fabs(a.v[1] - b.v[1]);
        const double dz = std::fabs(a.v[2] - b.v[2]);
        const double diff = std::sqrt(dx * dx + dy * dy + dz * dz);
        std::printf("%3d  (%6.3f %6.3f %6.3f)  (%6.3f %6.3f %6.3f)  %6.4f%s\n",
                    i,
                    a.v[0], a.v[1], a.v[2],
                    b.v[0], b.v[1], b.v[2],
                    diff,
                    diff > 0.005 ? "   <-- 不一致" : "");
    }

    // 手指末端相对腕部的距离：如果右手塌陷，这个值会明显偏小
    double left_reach = 0.0;
    double right_reach = 0.0;
    for (int i = 0; i < SkeletonPoseBuilder::kBoneCount; ++i)
    {
        const auto& lp = left[i].position;
        const auto& rp = right[i].position;
        left_reach += std::sqrt(lp.v[0] * lp.v[0] + lp.v[1] * lp.v[1] + lp.v[2] * lp.v[2]);
        right_reach += std::sqrt(rp.v[0] * rp.v[0] + rp.v[1] * rp.v[1] + rp.v[2] * rp.v[2]);
    }
    std::printf("\n所有骨骼位置模长之和: 左=%.4f  右=%.4f  比值=%.3f\n",
                left_reach, right_reach, left_reach > 0 ? right_reach / left_reach : 0.0);
    return 0;
}
