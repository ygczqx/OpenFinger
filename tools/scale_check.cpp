#include "driver/SkeletonPoseBuilder.h"
#include "driver/VrMath.h"

#include <cmath>
#include <cstdio>

using namespace openfinger;

// 四元数 -> 3x3 旋转矩阵，返回行列式（右手系应为 +1，反射是 -1）
static double DetOfQuaternion(const vr::HmdQuaternionf_t& q)
{
    const double n = std::sqrt(q.w * q.w + q.x * q.x + q.y * q.y + q.z * q.z);
    if (n <= 1e-9)
    {
        return 0.0;
    }

    const double w = q.w / n, x = q.x / n, y = q.y / n, z = q.z / n;

    const double m[3][3] = {
        { 1 - 2 * (y * y + z * z), 2 * (x * y - w * z), 2 * (x * z + w * y) },
        { 2 * (x * y + w * z), 1 - 2 * (x * x + z * z), 2 * (y * z - w * x) },
        { 2 * (x * z - w * y), 2 * (y * z + w * x), 1 - 2 * (x * x + y * y) },
    };

    const double det =
        m[0][0] * (m[1][1] * m[2][2] - m[1][2] * m[2][1]) -
        m[0][1] * (m[1][0] * m[2][2] - m[1][2] * m[2][0]) +
        m[0][2] * (m[1][0] * m[2][1] - m[1][1] * m[2][0]);

    return det;
}

static double Norm(const vr::HmdQuaternionf_t& q)
{
    return std::sqrt(q.w * q.w + q.x * q.x + q.y * q.y + q.z * q.z);
}

static int CheckHand(const char* label, const vr::VRBoneTransform_t* bones)
{
    int bad_det = 0;
    int bad_norm = 0;
    double min_det = 1e9, max_det = -1e9;

    for (int i = 0; i < SkeletonPoseBuilder::kBoneCount; ++i)
    {
        const double qn = Norm(bones[i].orientation);
        if (std::fabs(qn - 1.0) > 1e-3)
        {
            ++bad_norm;
        }

        const double det = DetOfQuaternion(bones[i].orientation);
        min_det = std::fmin(min_det, det);
        max_det = std::fmax(max_det, det);
        if (det < 0.5)
        {
            ++bad_det;
        }
    }

    std::printf("%s: 非单位四元数 %d 个, 负尺度(det<0.5) %d 个, det 范围 [%.3f, %.3f]\n",
                label, bad_norm, bad_det, min_det, max_det);
    return bad_det;
}

int main()
{
    SkeletonPoseBuilder builder;

    std::array<float, kFingerCount> bends {};
    std::array<float, kFingerCount> splays {};

    vr::VRBoneTransform_t left[SkeletonPoseBuilder::kBoneCount];
    vr::VRBoneTransform_t right[SkeletonPoseBuilder::kBoneCount];

    double worst_left = 0.0, worst_right = 0.0;

    // 分别测：全 0、全弯、张开
    const float scenarios[3] = { 0.0f, 1.0f, 0.0f };
    const float splay_scenarios[3] = { 0.0f, 0.0f, 1.0f };

    for (int s = 0; s < 3; ++s)
    {
        bends.fill(scenarios[s]);
        splays.fill(splay_scenarios[s]);

        builder.BuildHand(HandSide::Left, bends, splays, left, left);
        builder.BuildHand(HandSide::Right, bends, splays, right, right);

        char buf[64];
        std::snprintf(buf, sizeof(buf), "左手(bend=%.0f splay=%.0f)", scenarios[s], splay_scenarios[s]);
        if (CheckHand(buf, left) > 0) worst_left += 1;

        std::snprintf(buf, sizeof(buf), "右手(bend=%.0f splay=%.0f)", scenarios[s], splay_scenarios[s]);
        if (CheckHand(buf, right) > 0) worst_right += 1;
    }

    std::printf("\n结论: 左手有问题的场景 %d 个, 右手有问题的场景 %d 个\n",
                static_cast<int>(worst_left), static_cast<int>(worst_right));
    return 0;
}
