#include "driver/SkeletonPoseBuilder.h"
#include "driver/VrMath.h"
#include <cmath>
#include <cstdio>
using namespace openfinger;
namespace openfinger { void SetBendAxesForDebug(int p, int i, int d); }
struct W { vr::HmdQuaternion_t q {}; vr::HmdVector3_t p {}; };
static W Compose(const W& parent, const vr::VRBoneTransform_t& local) {
    W w; w.q = parent.q * ToDoubleQuaternion(local.orientation);
    w.p = parent.p + (ToVector3(local.position) * parent.q); return w;
}
// 计算某根骨骼相对父骨骼的扭转角（twist）：把相对旋转分解为 swing+twist
static double RelativeTwistDeg(const vr::HmdQuaternion_t& parent, const vr::HmdQuaternion_t& child) {
    vr::HmdQuaternion_t rel = { parent.w * child.w + parent.x * child.x + parent.y * child.y + parent.z * child.z,
                                parent.w * child.x - parent.x * child.w - parent.y * child.z + parent.z * child.y,
                                parent.w * child.y + parent.x * child.z - parent.y * child.w - parent.z * child.x,
                                parent.w * child.z - parent.x * child.y + parent.y * child.x - parent.z * child.w };
    if (rel.w < 0) { rel.w = -rel.w; rel.x = -rel.x; rel.y = -rel.y; rel.z = -rel.z; }
    // twist 分量沿 X 轴
    const double tw = 2.0 * std::atan2(rel.x, rel.w);
    return tw * 180.0 / 3.14159265358979;
}
int main() {
    SkeletonPoseBuilder b;
    std::array<float, kFingerCount> bends {}, splays {};
    bends.fill(1.0f);
    vr::VRBoneTransform_t bones[SkeletonPoseBuilder::kBoneCount];
    for (int axis = 1; axis <= 3; ++axis) {
        SetBendAxesForDebug(axis, axis, axis);
        b.BuildHand(HandSide::Right, bends, splays, bones, bones);
        double maxTwist = 0.0;
        for (int f = 0; f < 4; ++f) {
            const int s = eBone_IndexFinger0 + f * 5;
            auto q = [&](int i) { return ToDoubleQuaternion(bones[s + i].orientation); };
            maxTwist = std::fmax(maxTwist, std::fabs(RelativeTwistDeg(q(0), q(1))));
            maxTwist = std::fmax(maxTwist, std::fabs(RelativeTwistDeg(q(1), q(2))));
            maxTwist = std::fmax(maxTwist, std::fabs(RelativeTwistDeg(q(2), q(3))));
        }
        std::printf("弯曲轴=%s  第三关节最大扭转 = %.2f 度\n",
                    axis == 1 ? "X" : (axis == 2 ? "Y" : "Z"), maxTwist);
    }
    return 0;
}
