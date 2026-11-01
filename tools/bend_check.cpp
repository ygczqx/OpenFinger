#include "driver/SkeletonPoseBuilder.h"
#include <cmath>
#include <cstdio>
using namespace openfinger;
int main() {
    SkeletonPoseBuilder builder;
    std::array<float, kFingerCount> bends {};
    std::array<float, kFingerCount> splays {};
    bends.fill(1.0f);
    vr::VRBoneTransform_t left[SkeletonPoseBuilder::kBoneCount];
    vr::VRBoneTransform_t right[SkeletonPoseBuilder::kBoneCount];
    builder.BuildHand(HandSide::Left, bends, splays, left, left);
    builder.BuildHand(HandSide::Right, bends, splays, right, right);
    auto tip = [](const vr::VRBoneTransform_t* bones, int idx) {
        const auto& p = bones[idx].position; return std::sqrt(p.v[0]*p.v[0] + p.v[1]*p.v[1] + p.v[2]*p.v[2]);
    };
    std::printf("食指末端位置: 左=(%.3f %.3f %.3f) 右=(%.3f %.3f %.3f)\n",
        left[26].position.v[0], left[26].position.v[1], left[26].position.v[2],
        right[26].position.v[0], right[26].position.v[1], right[26].position.v[2]);
    std::printf("中指末端位置: 左=(%.3f %.3f %.3f) 右=(%.3f %.3f %.3f)\n",
        left[27].position.v[0], left[27].position.v[1], left[27].position.v[2],
        right[27].position.v[0], right[27].position.v[1], right[27].position.v[2]);
    return 0;
}
