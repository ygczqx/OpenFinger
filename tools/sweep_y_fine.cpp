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
static void DirOf(const vr::VRBoneTransform_t* b, const W& wrist, int base, int count, double* out) {
    W w0 = Compose(wrist, b[base]); W cur = w0;
    for (int i = 1; i < count; ++i) cur = Compose(cur, b[base + i]);
    double dx = cur.p.v[0]-w0.p.v[0], dy = cur.p.v[1]-w0.p.v[1], dz = cur.p.v[2]-w0.p.v[2];
    double len = std::sqrt(dx*dx+dy*dy+dz*dz);
    if (len > 1e-6) { dx/=len; dy/=len; dz/=len; }
    out[0]=dx; out[1]=dy; out[2]=dz;
}
int main() {
    SkeletonPoseBuilder b;
    std::array<float, kFingerCount> bends {}, splays {};
    vr::VRBoneTransform_t bones[SkeletonPoseBuilder::kBoneCount];
    std::printf(" Y角   食指           中指           无名          小指          拇指\n");
    for (int deg = 25; deg <= 60; deg += 5) {
        SetRightFingerRootCorrectionForDebug(0.0f, (float)deg, 0.0f);
        b.BuildHand(HandSide::Right, bends, splays, bones, bones);
        W root {}; root.q = IdentityQuaternion(); root.p = {0,0,0};
        W wrist = Compose(root, bones[eBone_Wrist]);
        double d[5][3];
        DirOf(bones, wrist, eBone_IndexFinger0, 5, d[0]);
        DirOf(bones, wrist, eBone_MiddleFinger0, 5, d[1]);
        DirOf(bones, wrist, eBone_RingFinger0, 5, d[2]);
        DirOf(bones, wrist, eBone_PinkyFinger0, 5, d[3]);
        DirOf(bones, wrist, eBone_Thumb0, 4, d[4]);
        std::printf("%4d", deg);
        for (int f = 0; f < 5; ++f) std::printf("  (%5.2f %5.2f %5.2f)", d[f][0], d[f][1], d[f][2]);
        std::printf("\n");
    }
    SetRightFingerRootCorrectionForDebug(0, 0, 0);
    return 0;
}
