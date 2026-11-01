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
static void Tip(const vr::VRBoneTransform_t* b, double* out) {
    W root {}; root.q = IdentityQuaternion(); root.p = {0,0,0};
    W wrist = Compose(root, b[eBone_Wrist]);
    W cur = Compose(wrist, b[eBone_MiddleFinger0]);
    for (int i = 1; i < 5; ++i) cur = Compose(cur, b[eBone_MiddleFinger0 + i]);
    out[0]=cur.p.v[0]; out[1]=cur.p.v[1]; out[2]=cur.p.v[2];
}
int main() {
    SkeletonPoseBuilder sb;
    std::array<float, kFingerCount> bends0 {}, splays {}, bends1 {};
    bends1.fill(1.0f);
    vr::VRBoneTransform_t b[SkeletonPoseBuilder::kBoneCount];
    for (int axis = 1; axis <= 3; ++axis) {
        SetBendAxesForDebug(axis, axis, axis);
        double t0[3], t1[3];
        sb.BuildHand(HandSide::Right, bends0, splays, b, b); Tip(b, t0);
        sb.BuildHand(HandSide::Right, bends1, splays, b, b); Tip(b, t1);
        double d[3] = { t1[0]-t0[0], t1[1]-t0[1], t1[2]-t0[2] };
        double len = std::sqrt(d[0]*d[0]+d[1]*d[1]+d[2]*d[2]);
        if (len > 1e-6) { d[0]/=len; d[1]/=len; d[2]/=len; }
        std::printf("轴=%s  弯曲时指尖移动方向 (%6.3f %6.3f %6.3f)  位移 %.3f m\n",
            axis==1?"X":(axis==2?"Y":"Z"), d[0], d[1], d[2], len);
    }
    return 0;
}
