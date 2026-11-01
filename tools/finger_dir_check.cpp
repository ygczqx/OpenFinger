#include "driver/SkeletonPoseBuilder.h"
#include "driver/VrMath.h"

#include <cmath>
#include <cstdio>

using namespace openfinger;

struct World { vr::HmdQuaternion_t q {}; vr::HmdVector3_t p {}; };

static World Compose(const World& parent, const vr::VRBoneTransform_t& local)
{
    World w;
    w.q = parent.q * ToDoubleQuaternion(local.orientation);
    w.p = parent.p + (ToVector3(local.position) * parent.q);
    return w;
}

int main()
{
    SkeletonPoseBuilder builder;
    std::array<float, kFingerCount> bends {};
    std::array<float, kFingerCount> splays {};
    vr::VRBoneTransform_t b[SkeletonPoseBuilder::kBoneCount];

    builder.BuildHand(HandSide::Right, bends, splays, b, b);

    World root {}; root.q = IdentityQuaternion(); root.p = { 0, 0, 0 };
    World wrist = Compose(root, b[eBone_Wrist]);

    std::printf("右手腕: (%.4f %.4f %.4f)\n\n", wrist.p.v[0], wrist.p.v[1], wrist.p.v[2]);

    struct Chain { const char* name; int base; };
    const Chain chains[4] = {
        { "食指", eBone_IndexFinger0 },
        { "中指", eBone_MiddleFinger0 },
        { "无名指", eBone_RingFinger0 },
        { "小指", eBone_PinkyFinger0 },
    };

    std::printf("手指  指根(X,Y,Z)                  指尖(X,Y,Z)                  指向(单位向量)\n");
    for (const auto& c : chains)
    {
        World w0 = Compose(wrist, b[c.base]);
        World w1 = Compose(w0, b[c.base + 1]);
        World w2 = Compose(w1, b[c.base + 2]);
        World w3 = Compose(w2, b[c.base + 3]);
        World w4 = Compose(w3, b[c.base + 4]);

        double dx = w4.p.v[0] - w0.p.v[0];
        double dy = w4.p.v[1] - w0.p.v[1];
        double dz = w4.p.v[2] - w0.p.v[2];
        const double len = std::sqrt(dx * dx + dy * dy + dz * dz);
        if (len > 1e-6) { dx /= len; dy /= len; dz /= len; }

        std::printf("%-6s (%6.3f %6.3f %6.3f)  (%6.3f %6.3f %6.3f)  (%5.2f %5.2f %5.2f)\n",
                    c.name,
                    w0.p.v[0], w0.p.v[1], w0.p.v[2],
                    w4.p.v[0], w4.p.v[1], w4.p.v[2],
                    dx, dy, dz);
    }

    // 拇指
    {
        World w0 = Compose(wrist, b[eBone_Thumb0]);
        World w1 = Compose(w0, b[eBone_Thumb1]);
        World w2 = Compose(w1, b[eBone_Thumb2]);
        World w3 = Compose(w2, b[eBone_Thumb3]);
        double dx = w3.p.v[0] - w0.p.v[0], dy = w3.p.v[1] - w0.p.v[1], dz = w3.p.v[2] - w0.p.v[2];
        const double len = std::sqrt(dx * dx + dy * dy + dz * dz);
        if (len > 1e-6) { dx /= len; dy /= len; dz /= len; }
        std::printf("%-6s (%6.3f %6.3f %6.3f)  (%6.3f %6.3f %6.3f)  (%5.2f %5.2f %5.2f)\n",
                    "拇指",
                    w0.p.v[0], w0.p.v[1], w0.p.v[2],
                    w3.p.v[0], w3.p.v[1], w3.p.v[2],
                    dx, dy, dz);
    }

    std::printf("\n坐标轴含义：X=左右(手掌宽度)  Y=上下   Z=前后(手指应指向 +Z 或 -Z)\n");
    return 0;
}
