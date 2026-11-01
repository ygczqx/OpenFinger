from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 1) 记录当前总线引脚，支持"仅在需要时重建"
rep('''static void hwBusBegin(int sda, int scl) {
  Wire.end();
  delayMicroseconds(200);''',
'''static int g_busSda = -99;
static int g_busScl = -99;

static void hwBusBegin(int sda, int scl) {
  Wire.end();
  g_busSda = -99;
  g_busScl = -99;
  delayMicroseconds(200);''',
    "记录总线引脚")

rep('''  Wire.begin(sda, scl, 50000);
  Wire.setTimeOut(40);
  delayMicroseconds(300);
}''',
'''  Wire.begin(sda, scl, 50000);
  Wire.setTimeOut(15);          // 超时缩短，异常时不会长时间卡住
  g_busSda = sda;
  g_busScl = scl;
  delayMicroseconds(300);
}

// 引脚没变就不重建总线（重建会带来几毫秒的卡顿）
static void hwBusEnsure(int sda, int scl) {
  if (sda != g_busSda || scl != g_busScl) {
    hwBusBegin(sda, scl);
  }
}''',
    "加入 hwBusEnsure")

# 2) 采样用 hwBusEnsure，失败时标记下次重建
rep('''  hwBusBegin(s->sda, s->scl);
  imuAddress = s->addr;

  uint8_t acc[6];
  uint8_t gyr[6];
  if (!hwReadRegs(s->addr, 0x12, acc, 6) || !hwReadRegs(s->addr, 0x0C, gyr, 6)) {
    s->failCount++;
    return;
  }''',
'''  hwBusEnsure(s->sda, s->scl);
  imuAddress = s->addr;

  uint8_t acc[6];
  uint8_t gyr[6];
  if (!hwReadRegs(s->addr, 0x12, acc, 6) || !hwReadRegs(s->addr, 0x0C, gyr, 6)) {
    s->failCount++;
    // 连续失败就下次强制重建总线
    if ((s->failCount % 3) == 0) {
      g_busSda = -99;
      g_busScl = -99;
    }
    return;
  }''',
    "采样用 ensure")

p.write_text(t, encoding="utf-8")
print("done")
