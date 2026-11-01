from pathlib import Path

# 1) 版本头：允许构建时覆盖
p = Path("src/firmware/common/openfinger_version.h")
t = p.read_text(encoding="utf-8")
if "#ifndef OPENFINGER_FIRMWARE_VERSION" not in t:
    t = t.replace('#define OPENFINGER_FIRMWARE_VERSION OPENFINGER_PRODUCT_VERSION',
                  '#ifndef OPENFINGER_FIRMWARE_VERSION\n#define OPENFINGER_FIRMWARE_VERSION OPENFINGER_PRODUCT_VERSION\n#endif', 1)
    p.write_text(t, encoding="utf-8")
    print("patched: openfinger_version.h 支持覆盖")

# 2) 新增 IMU 构建环境
p = Path("src/firmware/esp32s3/platformio.ini")
t = p.read_text(encoding="utf-8")
if "env:esp32s3-imu" not in t:
    t = t.rstrip() + '''

; IMU 固件（BMI160）：版本号独立为 0.1.0-imu
[env:esp32s3-imu]
platform = espressif32
board = openfinger_esp32s3_supermini
framework = arduino
monitor_speed = 115200
upload_speed = 460800
build_flags =
    -I../common
    -DARDUINO_USB_MODE=1
    -DARDUINO_USB_CDC_ON_BOOT=1
    -DOPENFINGER_BOARD_TARGET=\\"esp32s3\\"
    -DOPENFINGER_LED_PIN=48
    -DOPENFINGER_LED_ACTIVE_LOW=0
    -DOPENFINGER_LED_IS_NEOPIXEL=1
    -DOPENFINGER_FIRMWARE_VERSION=\\"0.1.0-imu\\"
'''
    p.write_text(t, encoding="utf-8")
    print("patched: platformio.ini 增加 env:esp32s3-imu")
