from pathlib import Path
p = Path("src/OpenFinger.Core/common/RuntimeState.cpp")
t = p.read_text(encoding="utf-8")

old = """    if (HasPoseOffset(frame.left.pose_offset) || HasPoseOffset(frame.right.pose_offset))
    {
        AppendPoseOffset(stream, frame.left.pose_offset);
        AppendPoseOffset(stream, frame.right.pose_offset);
    }

    return stream.str();"""
new = """    if (HasPoseOffset(frame.left.pose_offset) || HasPoseOffset(frame.right.pose_offset))
    {
        AppendPoseOffset(stream, frame.left.pose_offset);
        AppendPoseOffset(stream, frame.right.pose_offset);
    }

    // 张开（splay）：有任何非零值才追加，保持老格式兼容
    bool has_splay = false;
    for (std::size_t index = 0; index < kFingerCount; ++index)
    {
        if (frame.left.splay[index] != 0.0f || frame.right.splay[index] != 0.0f)
        {
            has_splay = true;
            break;
        }
    }

    if (has_splay)
    {
        stream << ",S";
        for (const auto value : frame.left.splay)
        {
            stream << "," << value;
        }
        for (const auto value : frame.right.splay)
        {
            stream << "," << value;
        }
    }

    return stream.str();"""
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: Serialize 追加 splay 块")
