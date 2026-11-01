from pathlib import Path
for path in ["src/firmware/esp32s3/src/main.cpp", "src/firmware/esp32c3/src/main.cpp"]:
    p = Path(path)
    t = p.read_text(encoding="utf-8")
    if "#include <Wire.h>" in t:
        print("skip:", path)
        continue
    anchor = "#include <Preferences.h>"
    if anchor in t:
        t = t.replace(anchor, anchor + "\n#include <Wire.h>", 1)
    else:
        t = "#include <Wire.h>\n" + t
    p.write_text(t, encoding="utf-8")
    print("patched:", path)
