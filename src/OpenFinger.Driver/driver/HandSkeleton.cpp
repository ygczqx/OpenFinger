#include "driver/HandSkeleton.h"

#include "driver/HandSkeletonPose.h"
#include "driver/VrMath.h"

#include <algorithm>
#include <cmath>

namespace openfinger
{

namespace
{

float Lerp(float a, float b, float t)
{
    return a + (b - a) * t;
}

void NormalizeQuaternion(vr::HmdQuaternionf_t* q)
{
    const double norm = std::sqrt(
        static_cast<double>(q->w) * q->w + static_cast<double>(q->x) * q->x
        + static_cast<double>(q->y) * q->y + static_cast<double>(q->z) * q->z);
    if (norm > 1e-9)
    {
        q->w = static_cast<float>(q->w / norm);
        q->x = static_cast<float>(q->x / norm);
        q->y = static_cast<float>(q->y / norm);
        q->z = static_cast<float>(q->z / norm);
    }
    else
    {
        q->w = 1.0f;
        q->x = q->y = q->z = 0.0f;
    }
}

void Slerp(const vr::HmdQuaternion_t& a, const vr::HmdQuaternion_t& b, float t, vr::HmdQuaternionf_t* out)
{
    double aw = a.w, ax = a.x, ay = a.y, az = a.z;
    double bw = b.w, bx = b.x, by = b.y, bz = b.z;

    double dot = aw * bw + ax * bx + ay * by + az * bz;
    if (dot < 0.0)
    {
        bw = -bw; bx = -bx; by = -by; bz = -bz;
        dot = -dot;
    }

    double wa, wb;
    if (dot > 0.9995)
    {
        wa = 1.0 - t;
        wb = t;
    }
    else
    {
        const double theta = std::acos(std::clamp(dot, -1.0, 1.0));
        const double sin_theta = std::sin(theta);
        wa = std::sin((1.0 - t) * theta) / sin_theta;
        wb = std::sin(t * theta) / sin_theta;
    }

    out->w = static_cast<float>(wa * aw + wb * bw);
    out->x = static_cast<float>(wa * ax + wb * bx);
    out->y = static_cast<float>(wa * ay + wb * by);
    out->z = static_cast<float>(wa * az + wb * bz);
    NormalizeQuaternion(out);
}

vr::HmdQuaternion_t AxisAngleDegrees(double degrees, double ax, double ay, double az)
{
    const double half = DegToRad(degrees) * 0.5;
    const double s = std::sin(half);
    return { std::cos(half), ax * s, ay * s, az * s };
}


} // namespace

int HandSkeleton::FingerFromBone(std::uint32_t bone_index)
{
    // OpenVR 的骨骼顺序：0=root，1=wrist，
    // 2..5=thumb，6..10=index，11..15=middle，16..20=ring，21..25=pinky，
    // 26..30=aux（thumb/index/middle/ring/pinky）
    if (bone_index >= 2 && bone_index <= 5)
    {
        return 0;
    }
    if (bone_index >= 6 && bone_index <= 10)
    {
        return 1;
    }
    if (bone_index >= 11 && bone_index <= 15)
    {
        return 2;
    }
    if (bone_index >= 16 && bone_index <= 20)
    {
        return 3;
    }
    if (bone_index >= 21 && bone_index <= 25)
    {
        return 4;
    }
    if (bone_index >= 26 && bone_index <= 30)
    {
        return static_cast<int>(bone_index) - 26;
    }
    return -1;
}

void HandSkeleton::Build(
    HandSide side,
    const std::array<float, kFingerCount>& curls,
    const std::array<float, kFingerCount>& splays,
    int wrist_rot_x_deg,
    int wrist_rot_y_deg,
    int wrist_rot_z_deg,
    vr::VRBoneTransform_t* out_transforms)
{
    if (out_transforms == nullptr)
    {
        return;
    }

    const bool right = (side == HandSide::Right);
    const vr::VRBoneTransform_t* open_pose = right ? kRightOpenPose : kLeftOpenPose;
    const vr::VRBoneTransform_t* fist_pose = right ? kRightFistPose : kLeftFistPose;

    float clamped_curls[kFingerCount] = {};
    for (std::size_t index = 0; index < kFingerCount; ++index)
    {
        clamped_curls[index] = std::clamp(curls[index], 0.0f, 1.0f);
    }

    for (std::uint32_t bone = 0; bone < kBoneCount; ++bone)
    {
        const int finger = FingerFromBone(bone);
        // 每根手指用自己的弯曲值，关节之间不做额外曲线整形：
        // 弯曲量直接由 IMU 相对四元数算出来（GUI 侧按 ImmersiveGloves 的算法），
        // 驱动只负责把 0..1 映射到"张开 → 握拳"这段旋转。
        const float t = (finger >= 0) ? clamped_curls[finger] : 0.0f;

        const vr::VRBoneTransform_t& open = open_pose[bone];
        const vr::VRBoneTransform_t& fist = fist_pose[bone];
        vr::VRBoneTransform_t& out = out_transforms[bone];

        out.position.v[0] = Lerp(open.position.v[0], fist.position.v[0], t);
        out.position.v[1] = Lerp(open.position.v[1], fist.position.v[1], t);
        out.position.v[2] = Lerp(open.position.v[2], fist.position.v[2], t);
        out.position.v[3] = Lerp(open.position.v[3], fist.position.v[3], t);

        // 旋转用 slerp（最短弧），避免四元数分量线性插值在中间段减速/扭一下
        Slerp(
            { open.orientation.w, open.orientation.x, open.orientation.y, open.orientation.z },
            { fist.orientation.w, fist.orientation.x, fist.orientation.y, fist.orientation.z },
            t,
            &out.orientation);
    }

    // splay（左右晃动）：IMU 路径下由 GUI 按"去掉 curl 后的 yaw"算出来，-1..1。
    // 作用在每根手指的掌骨上——掌骨一转，整根手指就跟着左右摆。
    // 轴向说明：Index 骨架里 curl 绕骨骼本地 Z，splay 就绕本地 Y。
    //
    // 关键：弯曲时 splay 必须按比例压小（ImmersiveGloves 的 "high curl, low splay" 规则）。
    // 单颗 IMU 的 curl 轴和实际指骨轴不可能完全重合，弯得越多，curl 就越会漏进 yaw，
    // 算出来一堆假 splay——不压的话手指一弯就往两边甩。
    {
        static const std::uint32_t kMetacarpal[5] = {
            eBone_Thumb0, eBone_IndexFinger0, eBone_MiddleFinger0, eBone_RingFinger0, eBone_PinkyFinger0,
        };
        static const float kSplayDegreesPerUnit = 18.0f;

        for (int finger = 0; finger < 5; ++finger)
        {
            const float curl = std::clamp(curls[finger], 0.0f, 1.0f);
            // curl=0 时保留 100% splay，curl=1 时压到 15%
            const float splay = std::clamp(splays[finger], -1.0f, 1.0f) * (1.0f - 0.85f * curl);
            if (std::abs(splay) < 0.01f)
            {
                continue;
            }

            vr::VRBoneTransform_t& bone = out_transforms[kMetacarpal[finger]];
            const vr::HmdQuaternion_t current = {
                bone.orientation.w, bone.orientation.x, bone.orientation.y, bone.orientation.z,
            };
            // 掌骨本地坐标系右乘。四指掌骨本地 Y 接近掌面法线；
            // 拇指例外（本地 Z 才接近法线且方向相反），用本地 -Z 保持同向张开。
            const double axis_x = 0.0;
            const double axis_y = (finger == 0) ? 0.0 : 1.0;
            const double axis_z = (finger == 0) ? -1.0 : 0.0;
            const vr::HmdQuaternion_t rotated = current * AxisAngleDegrees(
                splay * kSplayDegreesPerUnit, axis_x, axis_y, axis_z);

            bone.orientation.w = static_cast<float>(rotated.w);
            bone.orientation.x = static_cast<float>(rotated.x);
            bone.orientation.y = static_cast<float>(rotated.y);
            bone.orientation.z = static_cast<float>(rotated.z);
            NormalizeQuaternion(&bone.orientation);
        }
    }

    // 腕骨额外旋转补偿：不同控制器（PICO / Index / Oculus）的"手"基准姿态可能差 90° 量级。
    if (wrist_rot_x_deg != 0 || wrist_rot_y_deg != 0 || wrist_rot_z_deg != 0)
    {
        vr::VRBoneTransform_t& wrist = out_transforms[1];
        vr::HmdQuaternion_t q = { wrist.orientation.w, wrist.orientation.x, wrist.orientation.y, wrist.orientation.z };

        if (wrist_rot_x_deg != 0)
        {
            q = q * AxisAngleDegrees(wrist_rot_x_deg, 1.0, 0.0, 0.0);
        }
        if (wrist_rot_y_deg != 0)
        {
            q = q * AxisAngleDegrees(wrist_rot_y_deg, 0.0, 1.0, 0.0);
        }
        if (wrist_rot_z_deg != 0)
        {
            q = q * AxisAngleDegrees(wrist_rot_z_deg, 0.0, 0.0, 1.0);
        }

        const double norm = std::sqrt(q.w * q.w + q.x * q.x + q.y * q.y + q.z * q.z);
        if (norm > 1e-9)
        {
            wrist.orientation.w = static_cast<float>(q.w / norm);
            wrist.orientation.x = static_cast<float>(q.x / norm);
            wrist.orientation.y = static_cast<float>(q.y / norm);
            wrist.orientation.z = static_cast<float>(q.z / norm);
        }
    }
}

} // namespace openfinger
