#include "driver/SkeletonPoseBuilder.h"
#include "driver/VrMath.h"
#include <cmath>
#include <cstdio>
#include <cstdlib>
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
    SetRightFingerRootCorrectionForDebug(0.0f, 45.0f, 0.0f);

    // 目标：右手拇指朝 前+外 = (+0.6, 0, +0.8)
    const double tx = 0.6, ty = 0.0, tz = 0.8;
    double best = 1e9; int bx = 0, by = 0, bz = 0;

    for (int x = 0; x < 360; x += 15) {
        for (int y = 0; y < 360; y += 15) {
            for (int z = 0; z < 360; z += 30) {
                SetRightThumbRootCorrectionForDebug((float)x, (float)y, (float)z);
                b.BuildHand(HandSide::Right, bends, splays, bones, bones);
                W root {}; root.q = IdentityQuaternion(); root.p = {0,0,0};
                W wrist = Compose(root, bones[eBone_Wrist]);
                double d[3];
                DirOf(bones, wrist, eBone_Thumb0, 4, d);
                const double err = std::pow(d[0]-tx,2) + std::pow(d[1]-ty,2) + std::pow(d[2]-tz,2);
                if (err < best) { best = err; bx = x; by = y; bz = z; }
            }
        }
    }

    SetRightThumbRootCorrectionForDebug((float)bx, (float)by, (float)bz);
    b.BuildHand(HandSide::Right, bends, splays, bones, bones);
    W root {}; root.q = IdentityQuaternion(); root.p = {0,0,0};
    W wrist = Compose(root, bones[eBone_Wrist]);
    double d[5][3];
    DirOf(bones, wrist, eBone_IndexFinger0, 5, d[1]);
    DirOf(bones, wrist, eBone_MiddleFinger0, 5, d[2]);
    DirOf(bones, wrist, eBone_RingFinger0, 5, d[3]);
    DirOf(bones, wrist, eBone_PinkyFinger0, 5, d[4]);
    DirOf(bones, wrist, eBone_Thumb0, 4, d[0]);

    std::printf("最佳拇指修正: X=%d  Y=%d  Z=%d   (误差 %.4f)\n", bx, by, bz, best);
    const char* names[5] = {"拇指","食指","中指","无名","小指"};
    for (int f = 0; f < 5; ++f)
        std::printf("  %s: (%6.3f %6.3f %6.3f)\n", names[f], d[f][0], d[f][1], d[f][2]);
    return 0;
}
