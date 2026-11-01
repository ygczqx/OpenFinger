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
static int g_axis = 0;
static double MidDirX, MidDirY, MidDirZ;
static void Measure() {
    SkeletonPoseBuilder b;
    std::array<float, kFingerCount> bends {}, splays {};
    vr::VRBoneTransform_t bones[SkeletonPoseBuilder::kBoneCount];
    b.BuildHand(HandSide::Right, bends, splays, bones, bones);
    W root {}; root.q = IdentityQuaternion(); root.p = {0,0,0};
    W wrist = Compose(root, bones[eBone_Wrist]);
    W w0 = Compose(wrist, bones[eBone_MiddleFinger0]);
    W cur = w0;
    for (int i = 1; i < 5; ++i) cur = Compose(cur, bones[eBone_MiddleFinger0 + i]);
    double dx = cur.p.v[0]-w0.p.v[0], dy = cur.p.v[1]-w0.p.v[1], dz = cur.p.v[2]-w0.p.v[2];
    double len = std::sqrt(dx*dx+dy*dy+dz*dz);
    if (len > 1e-6) { dx/=len; dy/=len; dz/=len; }
    MidDirX = dx; MidDirY = dy; MidDirZ = dz;
}
int main() {
    const char* names[3] = { "X", "Y", "Z" };
    for (int axis = 0; axis < 3; ++axis) {
        std::printf("\n=== 绕 %s 轴 ===\n   角度   中指方向(X,Y,Z)\n", names[axis]);
        for (int deg = 0; deg <= 350; deg += 30) {
            const float x = axis == 0 ? (float)deg : 0.0f;
            const float y = axis == 1 ? (float)deg : 0.0f;
            const float z = axis == 2 ? (float)deg : 0.0f;
            SetRightFingerRootCorrectionForDebug(x, y, z);
            Measure();
            std::printf("  %4d   (%6.3f %6.3f %6.3f)\n", deg, MidDirX, MidDirY, MidDirZ);
        }
    }
    SetRightFingerRootCorrectionForDebug(0, 0, 0);
    return 0;
}
