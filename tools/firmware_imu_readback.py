from pathlib import Path
p = Path("src/firmware/esp32c3/esp32c3-openfinger.ino")
t = p.read_text(encoding="utf-8")

old = '''  imuPresent = true;
  imuNextMs = 0;
  Serial.printf("BMI160 ready addr=0x%02X sda=%d scl=%d hz=%d\\n", imuAddress, imuSdaPin, imuSclPin, imuHz);'''
new = '''  imuPresent = true;
  imuNextMs = 0;

  // 回读关键寄存器，确认配置真的写进去了
  uint8_t rb[4] = {0, 0, 0, 0};
  imuReadRegsBytewise(0x40, rb, 4);   // 0x40 ACC_CONF, 0x41 ACC_RANGE, 0x42 GYR_CONF, 0x43 GYR_RANGE
  uint8_t pmu = 0;
  imuReadRegsBytewise(0x03, &pmu, 1); // 0x03 PMU_STATUS: [3:2] gyro, [1:0] accel (0=suspend,1=normal)
  Serial.printf("BMI160 ready addr=0x%02X sda=%d scl=%d hz=%d cfg=[%02X %02X %02X %02X] pmu=0x%02X\\n",
                imuAddress, imuSdaPin, imuSclPin, imuHz, rb[0], rb[1], rb[2], rb[3], pmu);'''
if t.count(old) != 1:
    raise SystemExit("count=" + str(t.count(old)))
t = t.replace(old, new, 1)
p.write_text(t, encoding="utf-8")
print("patched: 回读配置 + PMU 状态")
