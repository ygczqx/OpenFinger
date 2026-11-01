#include "driver/SkeletonPoseBuilder.h"
#include "driver/VrMath.h"
#include <cmath>
#include <cstdio>
using namespace openfinger;
namespace openfinger {
    void SetRightFingerRootCorrectionForDebug(float x, float y, float z);
    void SetRightThumbRootCorrectionForDebug(float x, float y, float z);
}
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
    SetRightFingerRootCorrectionForDebug(0.0f, 45.0f, 0.0f);   // 四指固定 45°

    const char* axes[3] = { "X", "Y", "Z" };
    for (int axis = 0; axis < 3; ++axis) {
        std::printf("\n=== 拇指修正 绕%s轴 ===\n", axes[axis]);
        for (int deg = 0; deg <= 350; deg += 30) {
            const float x = axis == 0 ? (float)deg : 0.0f;
            const float y = axis == 1 ? (float)deg : 0.0f;
            const float z = axis == 2 ? (float)deg : 0.0f;
            SetRightThumbRootCorrectionForDebug(x, y, z);
            b.BuildHand(HandSide::Right, bends, splays, bones, bones);
            W root {}; root.q = IdentityQuaternion(); root.p = {0,0,0};
            W wrist = Compose(root, bones[eBone_Wrist]);
            double d[3];
            DirOf(bones, wrist, eBone_Thumb0, 4, d);
            std::printf("  %4d  (%6.3f %6.3f %6.3f)\n", deg, d[0], d[1], d[2]);
        }
    }
    return 0;
}
