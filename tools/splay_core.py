from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent


def patch(path, old, new, label, expect=1):
    t = path.read_text(encoding="utf-8")
    n = t.count(old)
    if n != expect:
        raise SystemExit(f"[{label}] count={n}")
    path.write_text(t.replace(old, new), encoding="utf-8")
    print("patched:", label)


# ===================== 1) Core：RuntimeState 增加 splay =====================
rs = ROOT / "src" / "OpenFinger.Core" / "common" / "RuntimeState.h"
patch(rs, "    std::array<FingerRuntimeState, kFingerCount> fingers {};",
      "    std::array<FingerRuntimeState, kFingerCount> fingers {};\n    // 张开（splay）：-1..1，正=外张，负=内收（IMU 模式才有）\n    std::array<float, kFingerCount> splay {};",
      "RuntimeState.h splay")

cpp = ROOT / "src" / "OpenFinger.Core" / "common" / "RuntimeState.cpp"

# 1.1 parts 数组加大，容纳尾部的 splay 块（1 + 5 + 5 = 11 个字段）
patch(cpp, "    std::array<std::string_view, kVirtualButtonPoseOffsetFieldCount> parts {};",
      "    constexpr std::size_t kSplayBlockFieldCount = 1 + 2 * kFingerCount;   // \"S\" + 左手 5 + 右手 5\n"
      "    std::array<std::string_view, kVirtualButtonPoseOffsetFieldCount + kSplayBlockFieldCount> parts {};",
      "parts 容量")

# 1.2 字段数判定：先剥掉可选 splay 块
patch(cpp, '''    const bool has_virtual_buttons = part_index == kVirtualButtonFieldCount || part_index == kVirtualButtonPoseOffsetFieldCount;
    const bool has_pose_offset = part_index == kPoseOffsetFieldCount || part_index == kVirtualButtonPoseOffsetFieldCount;
    if ((part_index != kBaseFieldCount && part_index != kVirtualButtonFieldCount
            && part_index != kPoseOffsetFieldCount && part_index != kVirtualButtonPoseOffsetFieldCount)
        || start <= line.size())
    {
        if (out_error != nullptr)
        {
            *out_error = "expected 31, 41, 43, or 53 CSV fields";
        }
        return false;
    }''',
'''    // 可选尾部 splay 块：...,"S",lh0..lh4,rh0..rh4
    std::size_t core_count = part_index;
    bool has_splay = false;
    if (core_count >= kSplayBlockFieldCount && parts[core_count - kSplayBlockFieldCount] == "S")
    {
        has_splay = true;
        core_count -= kSplayBlockFieldCount;
    }

    const bool has_virtual_buttons = core_count == kVirtualButtonFieldCount || core_count == kVirtualButtonPoseOffsetFieldCount;
    const bool has_pose_offset = core_count == kPoseOffsetFieldCount || core_count == kVirtualButtonPoseOffsetFieldCount;
    if ((core_count != kBaseFieldCount && core_count != kVirtualButtonFieldCount
            && core_count != kPoseOffsetFieldCount && core_count != kVirtualButtonPoseOffsetFieldCount)
        || start <= line.size())
    {
        if (out_error != nullptr)
        {
            *out_error = "expected 31/41/43/53 CSV fields (optionally followed by S block)";
        }
        return false;
    }''',
      "字段数判定")

# 1.3 解析 splay
patch(cpp, '''    float left_joystick_x = 0.0f;''',
'''    std::array<float, kFingerCount> left_splay {};
    std::array<float, kFingerCount> right_splay {};
    if (has_splay)
    {
        for (std::size_t index = 0; index < kFingerCount; ++index)
        {
            if (!ParseFloat(parts[core_count + 1 + index], &left_splay[index])
                || !ParseFloat(parts[core_count + 1 + kFingerCount + index], &right_splay[index]))
            {
                if (out_error != nullptr)
                {
                    *out_error = "invalid splay field";
                }
                return false;
            }
        }
    }

    float left_joystick_x = 0.0f;''',
      "解析 splay")

print("core 完成")
