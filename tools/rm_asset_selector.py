from pathlib import Path

p = Path("src/OpenFinger.Control/AppUpdateService.cs")
lines = p.read_text(encoding="utf-8").splitlines(keepends=True)

start = next(i for i, l in enumerate(lines)
             if "private static (string name, string downloadUrl) SelectPrimaryAsset" in l)

# 从方法起始往下找第一个“方法闭合”行：行内容恰为 "    }" 且下一行是 "}"
end = None
for i in range(start, len(lines)):
    if lines[i].rstrip() == "    }" and i + 1 < len(lines) and lines[i + 1].rstrip() == "}":
        end = i
        break

if end is None:
    raise SystemExit("could not locate method end")

del lines[start:end + 1]
p.write_text("".join(lines), encoding="utf-8", newline="")
print("removed SelectPrimaryAsset lines", start, end)
