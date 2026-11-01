#include "driver/SkeletonPoseBuilder.h"
#include "driver/VrMath.h"
#include <cmath>
#include <cstdio>
using namespace openfinger;
struct W { vr::HmdQuaternion_t q {}; vr::HmdVector3_t p {}; };
static W Compose(const W& parent, const vr::VRBoneTransform_t& local) {
    W w; w.q = parent.q * ToDoubleQuaternion(local.orientation);
    w.p = parent.p + (ToVector3(local.position) * parent.q); return w;
}
int main() {
    SkeletonPoseBuilder b;
    std::array<float, kFingerCount> bends {}, splays {};
    vr::VRBoneTransform_t bones[SkeletonPoseBuilder::kBoneCount];
    for (int s = 0; s < 2; ++s) {
        const HandSide side = s == 0 ? HandSide::Left : HandSide::Right;
        b.BuildHand(side, bends, splays, bones, bones);
        W root {}; root.q = IdentityQuaternion(); root.p = {0,0,0};
        W wrist = Compose(root, bones[eBone_Wrist]);
        std::printf("\n%s手  腕:(%.3f %.3f %.3f)\n", s == 0 ? "左" : "右",
                    wrist.p.v[0], wrist.p.v[1], wrist.p.v[2]);
        const int starts[5] = { eBone_Thumb0, eBone_IndexFinger0, eBone_MiddleFinger0, eBone_RingFinger0, eBone_PinkyFinger0 };
        const char* names[5] = { "拇指", "食指", "中指", "无名", "小指" };
        for (int f = 0; f < 5; ++f) {
            W cur = Compose(wrist, bones[starts[f]]);
            const double bx = cur.p.v[0], by = cur.p.v[1], bz = cur.p.v[2];
            for (int i = 1; i < 5; ++i) cur = Compose(cur, bones[starts[f] + i]);
            const double dx = cur.p.v[0]-bx, dy = cur.p.v[1]-by, dz = cur.p.v[2]-bz;
            std::printf("  %s 指根(%.3f %.3f %.3f) 长度 %.1f cm 末端(%.3f %.3f %.3f)\n",
                        names[f], bx, by, bz, std::sqrt(dx*dx+dy*dy+dz*dz)*100.0,
                        cur.p.v[0], cur.p.v[1], cur.p.v[2]);
        }
    }
    return 0;
}
