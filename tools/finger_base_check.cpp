#include "driver/SkeletonPoseBuilder.h"
#include "driver/VrMath.h"

#include <cmath>
#include <cstdio>

using namespace openfinger;

struct World
{
    vr::HmdQuaternion_t q {};
    vr::HmdVector3_t p {};
};

static World Compose(const World& parent, const vr::VRBoneTransform_t& local)
{
    World w;
    w.q = parent.q * ToDoubleQuaternion(local.orientation);
    const vr::HmdVector3_t lp = ToVector3(local.position);
    w.p = parent.p + (lp * parent.q);
    return w;
}

int main()
{
    SkeletonPoseBuilder builder;
    std::array<float, kFingerCount> bends {};
    std::array<float, kFingerCount> splays {};
    vr::VRBoneTransform_t bones[SkeletonPoseBuilder::kBoneCount];

    for (int sideIndex = 0; sideIndex < 2; ++sideIndex)
    {
        const HandSide side = sideIndex == 0 ? HandSide::Left : HandSide::Right;
        builder.BuildHand(side, bends, splays, bones, bones);

        World root {};
        root.q = IdentityQuaternion();
        root.p = { 0.0f, 0.0f, 0.0f };

        World wrist = Compose(root, bones[eBone_Wrist]);

        std::printf("\n=== %s手 ===\n", sideIndex == 0 ? "左" : "右");
        std::printf("腕部世界位置: (%.4f %.4f %.4f)\n", wrist.p.v[0], wrist.p.v[1], wrist.p.v[2]);

        struct FingerRoot { const char* name; int bone; };
        const FingerRoot roots[5] = {
            { "拇指", eBone_Thumb0 },
            { "食指", eBone_IndexFinger0 },
            { "中指", eBone_MiddleFinger0 },
            { "无名指", eBone_RingFinger0 },
            { "小指", eBone_PinkyFinger0 },
        };

        World base[5];
        for (int i = 0; i < 5; ++i)
        {
            base[i] = Compose(wrist, bones[roots[i].bone]);
            std::printf("%s指根: (%.4f %.4f %.4f)\n",
                        roots[i].name, base[i].p.v[0], base[i].p.v[1], base[i].p.v[2]);
        }

        // 四指指根两两距离
        std::printf("四指指根间距: ");
        for (int i = 1; i < 5; ++i)
        {
            for (int j = i + 1; j < 5; ++j)
            {
                const float dx = base[i].p.v[0] - base[j].p.v[0];
                const float dy = base[i].p.v[1] - base[j].p.v[1];
                const float dz = base[i].p.v[2] - base[j].p.v[2];
                std::printf("%.3fcm ", std::sqrt(dx * dx + dy * dy + dz * dz) * 100.0f);
            }
        }
        std::printf("\n");
    }
    return 0;
}
