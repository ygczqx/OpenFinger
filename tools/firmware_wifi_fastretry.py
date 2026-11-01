from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 连接超时 25s -> 12s
rep("const unsigned long CONNECT_TIMEOUT_MS = 25000;",
    "const unsigned long CONNECT_TIMEOUT_MS = 12000;   // 12 秒连不上就重试，加快自愈",
    "CONNECT_TIMEOUT_MS")

# 退避：2/4/8/16/30 -> 1/2/4/8 封顶 8 秒
rep("""  // 2s → 4s → 8s → 16s → 30s 封顶，避免连续失败时把射频和串口日志打满。
  const uint8_t shift = wifiRetryCount > 4 ? 4 : wifiRetryCount;
  unsigned long backoff = 2000UL << shift;
  if (backoff > 30000UL) {
    backoff = 30000UL;
  }""",
    """  // 1s → 2s → 4s → 8s 封顶，失败后快速重试，避免长时间连不上
  const uint8_t shift = wifiRetryCount > 3 ? 3 : wifiRetryCount;
  unsigned long backoff = 1000UL << shift;
  if (backoff > 8000UL) {
    backoff = 8000UL;
  }""",
    "退避参数")

p.write_text(t, encoding="utf-8")
print("done")
