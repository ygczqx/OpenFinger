from pathlib import Path
p = Path("src/OpenFinger.Core/common/RuntimeState.cpp")
t = p.read_text(encoding="utf-8")

old = """        &parsed.right);

    *out_frame = parsed;"""
new = """        &parsed.right);

    parsed.left.splay = left_splay;
    parsed.right.splay = right_splay;

    *out_frame = parsed;"""
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("patched: splay 写入 frame")
