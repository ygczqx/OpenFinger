from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DRV = ROOT / "src" / "OpenFinger.Driver" / "driver"


def patch(path, old, new, label, expect=1):
    t = path.read_text(encoding="utf-8")
    n = t.count(old)
    if n != expect:
        raise SystemExit(f"[{label}] count={n}")
    path.write_text(t.replace(old, new), encoding="utf-8")
    print("patched:", label)


# 1) 头文件：加 splays 参数
h = DRV / "SkeletonPoseBuilder.h"
patch(h, '''    void BuildHand(
        HandSide side,
        const std::array<float, kFingerCount>& bends,
        vr::VRBoneTransform_t* without_controller,
        vr::VRBoneTransform_t* with_controller) const;

private:
    void BuildCommonHand(HandSide side, const std::array<float, kFingerCount>& bends, vr::VRBoneTransform_t* out_transforms) const;''',
'''    // splays: -1..1，正=外张、负=内收（没有数据就传全 0）
    void BuildHand(
        HandSide side,
        const std::array<float, kFingerCount>& bends,
        const std::array<float, kFingerCount>& splays,
        vr::VRBoneTransform_t* without_controller,
        vr::VRBoneTransform_t* with_controller) const;

private:
    void BuildCommonHand(
        HandSide side,
        const std::array<float, kFingerCount>& bends,
        const std::array<float, kFingerCount>& splays,
        vr::VRBoneTransform_t* out_transforms) const;''',
      "SkeletonPoseBuilder.h")

# 2) 实现：应用 splay
c = DRV / "SkeletonPoseBuilder.cpp"
patch(c, '''void SkeletonPoseBuilder::BuildHand(
    HandSide side,
    const std::array<float, kFingerCount>& bends,
    vr::VRBoneTransform_t* without_controller,
    vr::VRBoneTransform_t* with_controller) const
{
    BuildCommonHand(side, bends, without_controller);
    BuildCommonHand(side, bends, with_controller);
}

void SkeletonPoseBuilder::BuildCommonHand(
    HandSide side,
    const std::array<float, kFingerCount>& bends,
    vr::VRBoneTransform_t* out_transforms) const''',
'''namespace
{
// splay 幅度：±1 对应脚掌骨 ±20 度
constexpr float kSplayMaxDegrees = 20.0f;

void ApplySplay(HandSimHand* hand, const std::array<float, kFingerCount>& splays)
{
    if (hand == nullptr)
    {
        return;
    }

    const auto clamp01 = [](float value)
    {
        return value < -1.0f ? -1.0f : (value > 1.0f ? 1.0f : value);
    };

    // 拇指：掌骨 + 近节各承担一半
    const float thumb = clamp01(splays[0]);
    hand->thumb.metacarpal.swing.v[1] += static_cast<float>(DegToRad(thumb * kSplayMaxDegrees));
    hand->thumb.proximal.swing.v[1] += static_cast<float>(DegToRad(thumb * kSplayMaxDegrees * 0.5f));

    // 四指：主要动掌骨，近节少量跟随
    for (int index = 0; index < 4; ++index)
    {
        const float splay = clamp01(splays[index + 1]);
        hand->fingers[index].metacarpal.swing.v[1] += static_cast<float>(DegToRad(splay * kSplayMaxDegrees));
        hand->fingers[index].proximal.swing.v[1] += static_cast<float>(DegToRad(splay * kSplayMaxDegrees * 0.5f));
    }
}
} // namespace

void SkeletonPoseBuilder::BuildHand(
    HandSide side,
    const std::array<float, kFingerCount>& bends,
    const std::array<float, kFingerCount>& splays,
    vr::VRBoneTransform_t* without_controller,
    vr::VRBoneTransform_t* with_controller) const
{
    BuildCommonHand(side, bends, splays, without_controller);
    BuildCommonHand(side, bends, splays, with_controller);
}

void SkeletonPoseBuilder::BuildCommonHand(
    HandSide side,
    const std::array<float, kFingerCount>& bends,
    const std::array<float, kFingerCount>& splays,
    vr::VRBoneTransform_t* out_transforms) const''',
      "SkeletonPoseBuilder.cpp 签名")

patch(c, '''    ApplyThumbBend(&hand, bends[0]);''',
'''    ApplySplay(&hand, splays);

    ApplyThumbBend(&hand, bends[0]);''',
      "应用 splay")

# 3) 调用方：传 splay
dev = DRV / "OpenFingerHandDevice.cpp"
patch(dev, "        skeleton_builder_.BuildHand(side_, effective_bends, without_controller, with_controller);",
      "        skeleton_builder_.BuildHand(side_, effective_bends, effective_splays, without_controller, with_controller);",
      "调用方 BuildHand")

print("done")
