#pragma once

#include "common/Config.h"
#include "openvr_driver.h"

#include <array>
#include <cstdint>

namespace openfinger
{

// 手部骨架输出。
//
// 设计取舍：不再用程序化生成（magic 四元数 / swing-twist / 各种轴修正），
// 而是直接用两套 Index 控制器的参考姿态（张开、握拳）做逐骨插值。
// 原因：程序化生成在左右手镜像、掌骨基变换、弯曲轴上反复踩坑，
// 而"张开 + 握拳两张表 + 线性插值"是现成手套驱动（LucidVR）用了很久的做法，
// 表现稳定、也便于按需求改角度。
//
// 右手不做运行时镜像推导，直接使用独立的右手姿态表（与左手互为镜像，
// 但掌骨按 Valve 约定做过 swap，所以不能由左手表直接算出来）。
//
// 骨骼索引是 OpenVR 固定顺序：0=root，1=wrist，2..5=thumb，6..10=index，
// 11..15=middle，16..20=ring，21..25=pinky，26..30=aux。
enum HandBoneIndex : std::uint32_t
{
    eBone_Root = 0,
    eBone_Wrist = 1,
    eBone_Thumb0 = 2,
    eBone_IndexFinger0 = 6,
    eBone_IndexFinger1 = 7,
    eBone_IndexFinger3 = 9,
    eBone_MiddleFinger0 = 11,
    eBone_RingFinger0 = 16,
    eBone_PinkyFinger0 = 21,
};

class HandSkeleton
{
public:
    static constexpr std::uint32_t kBoneCount = 31;

    // curls：五指弯曲 0..1（0 = 完全张开，1 = 握拳），顺序 thumb/index/middle/ring/pinky。
    // splays：五指横向张开 -1..1。当前手套协议不上报，保留接口（传 0）。
    // wrist_rot_*_deg：腕骨额外旋转补偿（度），用于对齐不同控制器（PICO / Index）的手部基准姿态。
    static void Build(
        HandSide side,
        const std::array<float, kFingerCount>& curls,
        const std::array<float, kFingerCount>& splays,
        int wrist_rot_x_deg,
        int wrist_rot_y_deg,
        int wrist_rot_z_deg,
        vr::VRBoneTransform_t* out_transforms);

private:
    static int FingerFromBone(std::uint32_t bone_index);
};

} // namespace openfinger
