#include "driver/SkeletonPoseBuilder.h"
#include "driver/VrMath.h"
#include <cmath>
#include <cstdio>
using namespace openfinger;
namespace openfinger { void SetRightFingerRootCorrectionForDebug(float x, float y, float z); }
struct W { vr::HmdQuaternion_t q {}; vr::HmdVector3_t p {}; };
static W Compose(const W& parent, const vr::VRBoneTransform_t& local) {
    W w; w.q = parent.q * ToDoubleQuaternion(local.orientation);
    w.p = parent.p + (ToVector3(local.position) * parent.q); return w;
}
int main() {
    SkeletonPoseBuilder b;
    std::array<float, kFingerCount> bends {}, splays {};
    vr::VRBoneTransform_t bones[SkeletonPoseBuilder::kBoneCount];
    std::printf("angleX  midDir(Z)  thumbDir(Z)\n");
    for (int deg = 0; deg <= 360; deg += 30) {
        SetRightFingerRootCorrectionForDebug((float)deg, 0.0f, 0.0f);
        b.BuildHand(HandSide::Right, bends, splays, bones, bones);
        W root {}; root.q = IdentityQuaternion(); root.p = {0,0,0};
        W wrist = Compose(root, bones[eBone_Wrist]);
        auto dir = [&](int base, int count) {
            W w0 = Compose(wrist, bones[base]);
            W cur = w0;
            for (int i = 1; i < count; ++i) cur = Compose(cur, bones[base + i]);
            double dx = cur.p.v[0]-w0.p.v[0], dy = cur.p.v[1]-w0.p.v[1], dz = cur.p.v[2]-w0.p.v[2];
            double len = std::sqrt(dx*dx+dy*dy+dz*dz); if (len > 1e-6) dz /= len;
            return dz;
        };
        std::printf("%6d  %8.3f  %8.3f\n", deg, dir(eBone_MiddleFinger0, 5), dir(eBone_Thumb0, 4));
    }
    return 0;
}
