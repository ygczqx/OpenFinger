from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")
old = "uint32_t imuSeq = 0;\nuint32_t imuNextMs = 0;"
new = "uint32_t imuSeq = 0;\nuint32_t imuNextMs = 0;\nstatic void imuApplyConfig();"
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: imuApplyConfig 前向声明")
