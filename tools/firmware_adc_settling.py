from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 1) 采样数 4 -> 8（更稳）
rep("static const int ADC_SAMPLES = 4;",
    "static const int ADC_SAMPLES = 8;",
    "ADC_SAMPLES")

# 2) 换道后丢掉多个样本 + 建立延时，解决通道间串扰
rep('''// 采样一个通道并取平均。
// 换通道后的第一次读数丢掉（ADC 采样保持需要建立时间），之后连续采样再平均；''',
'''// 采样一个通道并取平均。
// 换通道后的前几个读数丢掉（ADC 采样保持 + 外部源阻抗需要建立时间），之后连续采样再平均；
// 只丢 1 个样本时，相邻通道的残压会污染读数（中指夹在中间最明显）。''',
    "注释")

rep('''  (void)analogRead(pin);

  long sum = 0;
  for (int k = 0; k < samples; k++) {
    sum += analogRead(pin);
  }

  return (int)(sum / samples);''',
'''  // 丢弃前 3 个样本：等采样保持电容把上一通道的残压泄放掉
  for (int k = 0; k < 3; k++) {
    (void)analogRead(pin);
  }

  // 多给一点建立时间（源阻抗 10k 级电位器 + 长线时尤其需要）
  delayMicroseconds(80);

  long sum = 0;
  for (int k = 0; k < samples; k++) {
    sum += analogRead(pin);
  }

  return (int)(sum / samples);''',
    "丢样本 + 建立延时")

p.write_text(t, encoding="utf-8")
print("done")
