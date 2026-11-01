import re
from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
lines = p.read_text(encoding="utf-8").splitlines(keepends=True)
out = []
i = 0
removed = 0
while i < len(lines):
    line = lines[i]
    if "OPENFINGER_HAPTIC_TEST" in line:
        if line.strip().startswith("#define"):
            removed += 1
            i += 1
            continue
        if line.strip().startswith("#if"):
            # 跳过整个 #if ... #endif
            depth = 1
            i += 1
            while i < len(lines) and depth > 0:
                s = lines[i].strip()
                if s.startswith("#if"):
                    depth += 1
                elif s.startswith("#endif"):
                    depth -= 1
                i += 1
            removed += 1
            continue
    out.append(line)
    i += 1
p.write_text("".join(out), encoding="utf-8")
print("清理条目:", removed)
print("残留:", "".join(out).count("OPENFINGER_HAPTIC_TEST"))
