/*
  OpenFinger ESP32-C3 USB Serial Provisioning + WiFi UDP ADC 30FPS

  USB-only 配网：
    - 配网/配置：USB Serial
    - ADC 实时数据：WiFi UDP 主动发送到电脑
    - GPIO0~GPIO4 ADC，30FPS，每通道 8 次采样平均

  Arduino:
    Board: ESP32C3 Dev Module
    USB CDC On Boot: Enabled

  LED:
    ESP32-C3 SuperMini: GPIO8, active low
*/

#include <Arduino.h>
#include <WiFi.h>
#include <Wire.h>
#include <WiFiUdp.h>
#include <Preferences.h>
#include "driver/temp_sensor.h"
#include "openfinger_pin_config.h"
#include "openfinger_version.h"

#ifndef OPENFINGER_BOARD_TARGET
#define OPENFINGER_BOARD_TARGET "esp32c3"
#endif

#ifndef OPENFINGER_IMU_ONLY
#define OPENFINGER_IMU_ONLY 0     // 1 = 纯 IMU 固件（无电位器/摇杆/按键/马达）
#endif

#ifndef OPENFINGER_FIRMWARE_VERSION
#define OPENFINGER_FIRMWARE_VERSION "dev"
#endif

#ifndef OPENFINGER_REPORT_HZ
#define OPENFINGER_REPORT_HZ 30
#endif

#ifndef OPENFINGER_LED_PIN
#define OPENFINGER_LED_PIN 8
#endif

#ifndef OPENFINGER_LED_ACTIVE_LOW
#define OPENFINGER_LED_ACTIVE_LOW 1
#endif

#ifndef OPENFINGER_LED_IS_NEOPIXEL
#define OPENFINGER_LED_IS_NEOPIXEL 0
#endif

#ifndef OPENFINGER_BATTERY_ADC_PIN
#define OPENFINGER_BATTERY_ADC_PIN -1
#endif

#ifndef OPENFINGER_BATTERY_DIVIDER_RATIO
#define OPENFINGER_BATTERY_DIVIDER_RATIO 2.0f
#endif

#ifndef OPENFINGER_BATTERY_EMPTY_VOLTAGE
#define OPENFINGER_BATTERY_EMPTY_VOLTAGE 3.30f
#endif

#ifndef OPENFINGER_BATTERY_FULL_VOLTAGE
#define OPENFINGER_BATTERY_FULL_VOLTAGE 4.20f
#endif

#ifndef OPENFINGER_BUTTON_SYSTEM_PIN
#define OPENFINGER_BUTTON_SYSTEM_PIN -1
#endif

#ifndef OPENFINGER_BUTTON_A_PIN
#define OPENFINGER_BUTTON_A_PIN -1
#endif

#ifndef OPENFINGER_BUTTON_B_PIN
#define OPENFINGER_BUTTON_B_PIN -1
#endif

#ifndef OPENFINGER_BATTERY_CHARGE_PIN
#define OPENFINGER_BATTERY_CHARGE_PIN -1
#endif

#ifndef OPENFINGER_BATTERY_CHARGE_ACTIVE_LOW
#define OPENFINGER_BATTERY_CHARGE_ACTIVE_LOW 1
#endif

// 纯 IMU 固件（OPENFINGER_IMU_ONLY=1）不包含电位器 / 摇杆 / 按键 / 马达：
// 这些默认值和全局量在 IMU 构建里根本不参与编译。
#if !OPENFINGER_IMU_ONLY
static const int DEFAULT_ADC_PINS[5] = {
  OPENFINGER_ADC_PIN_THUMB,
  OPENFINGER_ADC_PIN_INDEX,
  OPENFINGER_ADC_PIN_MIDDLE,
  OPENFINGER_ADC_PIN_RING,
  OPENFINGER_ADC_PIN_PINKY
};
static const uint8_t DEFAULT_ADC_MASK = 0b11111;
static const int DEFAULT_JOYSTICK_VRX_PIN = OPENFINGER_JOYSTICK_VRX_PIN;
static const int DEFAULT_JOYSTICK_VRY_PIN = OPENFINGER_JOYSTICK_VRY_PIN;
static const int DEFAULT_JOYSTICK_SW_PIN = OPENFINGER_JOYSTICK_SW_PIN;
static const int DEFAULT_BUTTON_SYSTEM_PIN = OPENFINGER_BUTTON_SYSTEM_PIN;
static const int DEFAULT_BUTTON_A_PIN = OPENFINGER_BUTTON_A_PIN;
static const int DEFAULT_BUTTON_B_PIN = OPENFINGER_BUTTON_B_PIN;
// 每通道平均次数。原来 8 次 + 每次 150 µs 忙等，5 指一帧要 7.5~8 ms；
// PC 端还有 EMA + 死区，设备端再做 8 次平均收益很低。改成 4 次、去掉人工延时，
// 只保留"换通道后丢弃第一次读数"的建立时间，一帧降到 ~1.5 ms。
static const int ADC_SAMPLES = 8;
#endif

static const int DEFAULT_TRACKING_SWITCH_PIN = OPENFINGER_TRACKING_SWITCH_PIN;
static const int DEFAULT_TRACKING_SWITCH_MODE = OPENFINGER_TRACKING_SWITCH_MODE;
static const int DEFAULT_BATTERY_ADC_PIN = OPENFINGER_BATTERY_ADC_PIN;
static const int DEFAULT_BATTERY_CHARGE_PIN = OPENFINGER_BATTERY_CHARGE_PIN;
static const uint32_t DEFAULT_ADC_FPS = OPENFINGER_REPORT_HZ;

#if !OPENFINGER_IMU_ONLY
int adcPins[5] = {
  OPENFINGER_ADC_PIN_THUMB,
  OPENFINGER_ADC_PIN_INDEX,
  OPENFINGER_ADC_PIN_MIDDLE,
  OPENFINGER_ADC_PIN_RING,
  OPENFINGER_ADC_PIN_PINKY
};
int joystickVrxPin = OPENFINGER_JOYSTICK_VRX_PIN;
int joystickVryPin = OPENFINGER_JOYSTICK_VRY_PIN;
int joystickSwPin = OPENFINGER_JOYSTICK_SW_PIN;
int buttonSystemPin = OPENFINGER_BUTTON_SYSTEM_PIN;
int buttonAPin = OPENFINGER_BUTTON_A_PIN;
int buttonBPin = OPENFINGER_BUTTON_B_PIN;
// 震动反馈引脚：按键（A/B/系统键）或摇杆按下时输出高电平
int hapticPin = -1;
#endif

int trackingSwitchPin = OPENFINGER_TRACKING_SWITCH_PIN;
int trackingSwitchMode = OPENFINGER_TRACKING_SWITCH_MODE;
int batteryAdcPin = OPENFINGER_BATTERY_ADC_PIN;
int batteryChargePin = OPENFINGER_BATTERY_CHARGE_PIN;

// 三个独立按键：参考 trackingSwitchInit 的写法（显式初始化 + 每帧直接读）。
// 引脚为 -1 表示"不使用按键"，不初始化、不读、上报为 0。
#if !OPENFINGER_IMU_ONLY
static void buttonInit() {
  const int pins[3] = { buttonSystemPin, buttonAPin, buttonBPin };
  for (int i = 0; i < 3; i++) {
    if (pins[i] >= 0) {
      pinMode(pins[i], INPUT_PULLUP);
    }
  }
}

// bit0 = 系统键, bit1 = A(左手 X), bit2 = B(左手 Y)
// 每次都重新 pinMode：配置热更新后不依赖任何缓存状态，重复设置的代价可忽略。
static int readButtonFlags() {
  int flags = 0;
  const int pins[3] = { buttonSystemPin, buttonAPin, buttonBPin };
  for (int i = 0; i < 3; i++) {
    if (pins[i] >= 0) {
      pinMode(pins[i], INPUT_PULLUP);
      if (digitalRead(pins[i]) == LOW) {
        flags |= (1 << i);
      }
    }
  }
  return flags;
}
#endif  // !OPENFINGER_IMU_ONLY

uint32_t adcFps = OPENFINGER_REPORT_HZ;
uint32_t adcIntervalMs = 1000 / OPENFINGER_REPORT_HZ;

Preferences prefs;
WiFiUDP udp;

String deviceName;
String serialLine;

String currentState = "booting";
String currentMessage = "";

String pendingSSID;
String pendingPassword;
bool connectRequested = false;
unsigned long connectStartMs = 0;
const unsigned long CONNECT_TIMEOUT_MS = 12000;   // 12 秒连不上就重试，加快自愈
// 最近一次真正发起连接用的凭据：断线重连时不用再读 NVS。
String lastSsid;
String lastPassword;

// 链路状态：固件自己维护，避免"设备上报 error 但数据其实在流"。
bool wifiLinkUp = false;
unsigned long nextWifiRetryMs = 0;
uint8_t wifiRetryCount = 0;

IPAddress hostIp;
uint16_t hostUdpPort = 39001;
// GUI 通过这个 UDP 端口下发配置命令（与上报端口分开，避免混流）
static const uint16_t OPENFINGER_UDP_CONTROL_PORT = 39002;
// 震动马达 PWM 占空比（0~255）：默认 200 ≈ 78%，震动强但不过热
#if !OPENFINGER_IMU_ONLY
int hapticDuty = 255;        // 震动强度 0~255，可由 OFADC_CFG 配置
// 震动一下的时长（毫秒）：按下瞬间触发，到点自动停，不持续振动
int hapticPulseMs = 320;     // 震动时长（毫秒），可由 OFADC_CFG 配置
bool hapticTestRequested = false;   // GUI 调完强度时触发一次试震
#endif

// ---------- BMI160 IMU ----------
#ifndef OPENFINGER_IMU_DEFAULT_SDA
#define OPENFINGER_IMU_DEFAULT_SDA -1
#endif
#ifndef OPENFINGER_IMU_DEFAULT_SCL
#define OPENFINGER_IMU_DEFAULT_SCL -1
#endif

int imuSdaPin = OPENFINGER_IMU_DEFAULT_SDA;   // <0 表示不启用 IMU
int imuSclPin = OPENFINGER_IMU_DEFAULT_SCL;
int imuHz = 50;              // 上报频率
bool imuSerialDebug = false; // 同时在串口打印 OFIMU
bool imuPresent = false;
uint8_t imuChipId = 0;
uint8_t imuAddress = 0x68;
uint32_t imuSeq = 0;
uint32_t imuNextMs = 0;
static void imuApplyConfig();

// 轴向映射：传感器实际安装方向与"X右/Y前/Z上"不一致时用来纠正。
// imuMap[i] = 第 i 个输出轴取自哪个原始轴(0=X,1=Y,2=Z)；imuMapSign[i] 为符号。
// 这份是纯 IMU 固件每颗传感器各自的映射（slot 0=手背 … 5=小指）；
// 单颗模式（电位器固件）只用 slot 0 这一份。
int imuMap[3] = {0, 1, 2};
int imuMapSign[3] = {1, 1, 1};

static bool imuReadRegsBytewise(uint8_t startReg, uint8_t* buffer, size_t length);

#ifndef OPENFINGER_IMU_MUX
#define OPENFINGER_IMU_MUX 0
#endif
#ifndef OPENFINGER_IMU_CHANNELS
#define OPENFINGER_IMU_CHANNELS 6
#endif

#if OPENFINGER_IMU_ONLY
// 每颗 IMU 的轴向映射：6 颗传感器朝向各不相同，必须单独配置，
// 否则一副手套里除了对齐的那颗，其余都会算错姿态。
int g_imuMap[OPENFINGER_IMU_CHANNELS][3] = {
    {0, 1, 2}, {0, 1, 2}, {0, 1, 2}, {0, 1, 2}, {0, 1, 2}, {0, 1, 2},
};
int g_imuMapSign[OPENFINGER_IMU_CHANNELS][3] = {
    {1, 1, 1}, {1, 1, 1}, {1, 1, 1}, {1, 1, 1}, {1, 1, 1}, {1, 1, 1},
};
#endif

#if OPENFINGER_IMU_ONLY
extern int g_imuCount;
extern bool g_tcaPresent;
extern int g_imuSda[OPENFINGER_IMU_CHANNELS];
extern int g_imuScl[OPENFINGER_IMU_CHANNELS];
// 每颗 IMU 的连续 I2C 读失败次数，供 statusJson 上报（g_imu 定义在后面，这里单独放一个数组）
extern uint32_t g_imuFail[OPENFINGER_IMU_CHANNELS];
static void imuCalibrateBias();
static void imuOnlyInit();
static void imuSoftScan(int sda, int scl, String* out);

// 解析 "1,3,5,7" 形式的引脚列表
static void parsePinList(const String& text, int* target, int count) {
  int index = 0;
  int i = 0;
  while (i < (int)text.length() && index < count) {
    while (i < (int)text.length() && (text[i] == ' ' || text[i] == ',')) i++;
    int sign = 1;
    if (i < (int)text.length() && (text[i] == '-' || text[i] == '+')) {
      if (text[i] == '-') sign = -1;
      i++;
    }
    int value = 0;
    bool hasDigit = false;
    while (i < (int)text.length() && isdigit(text[i])) {
      value = value * 10 + (text[i] - '0');
      hasDigit = true;
      i++;
    }
    if (hasDigit) {
      target[index++] = (value <= 48) ? sign * value : -1;
    }
  }
}
#endif

// 把 6 路 IMU 引脚拼回 "a,b,c,d,e,f" 形式，用于写 NVS / 上报
static String buildPinListText(const int* pins, int count) {
  String out;
  for (int i = 0; i < count; i++) {
    if (i > 0) out += ',';
    out += String(pins[i]);
  }
  return out;
}

// 把 imuMap/imuMapSign 拼回 "x,-z,y" 形式
static String imuMapToText() {
  String out;
  for (int i = 0; i < 3; i++) {
    if (i > 0) out += ',';
    if (imuMapSign[i] < 0) out += '-';
    const int axis = (imuMap[i] >= 0 && imuMap[i] <= 2) ? imuMap[i] : i;
    out += (char)('x' + axis);
  }
  return out;
}

#if OPENFINGER_IMU_ONLY
// 把 slot 的映射拼成 "x,-z,y"
static String imuSlotMapToText(uint8_t slot) {
  String out;
  if (slot >= OPENFINGER_IMU_CHANNELS) {
    return "x,y,z";
  }
  for (int i = 0; i < 3; i++) {
    if (i > 0) out += ',';
    if (g_imuMapSign[slot][i] < 0) out += '-';
    const int axis = (g_imuMap[slot][i] >= 0 && g_imuMap[slot][i] <= 2) ? g_imuMap[slot][i] : i;
    out += (char)('x' + axis);
  }
  return out;
}

// 6 颗各自的映射列表，形如 "x,y,z|x,y,z|-x,y,z|..."，竖线分隔
static String imuMapListToText() {
  String out;
  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
    if (slot > 0) out += '|';
    out += imuSlotMapToText(slot);
  }
  return out;
}

// 解析单颗的映射文本，写入 g_imuMap/g_imuMapSign；返回是否解析到至少一个轴
static bool imuParseSlotMap(const String& text, uint8_t slot) {
  if (slot >= OPENFINGER_IMU_CHANNELS) {
    return false;
  }

  int axis = 0;
  int i = 0;
  bool any = false;
  while (i < (int)text.length() && axis < 3) {
    int sign = 1;
    while (i < (int)text.length() && (text[i] == ' ' || text[i] == ',')) i++;
    if (i < (int)text.length() && (text[i] == '-' || text[i] == '+')) {
      if (text[i] == '-') sign = -1;
      i++;
    }
    if (i < (int)text.length()) {
      const char c = tolower(text[i]);
      const int src = (c == 'x') ? 0 : (c == 'y') ? 1 : (c == 'z') ? 2 : -1;
      if (src >= 0) {
        g_imuMap[slot][axis] = src;
        g_imuMapSign[slot][axis] = sign;
        axis++;
        any = true;
      }
      i++;
    }
  }
  return any;
}

// 解析整串：既接受 "a|b|c|d|e|f"，也接受老格式的单份 "x,y,z"（这时 6 颗统一使用）
static void imuApplyMapListText(const String& text) {
  if (text.indexOf('|') < 0) {
    for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
      imuParseSlotMap(text, slot);
    }
    return;
  }

  int start = 0;
  uint8_t slot = 0;
  while (start <= (int)text.length() && slot < OPENFINGER_IMU_CHANNELS) {
    int end = text.indexOf('|', start);
    if (end < 0) end = text.length();
    imuParseSlotMap(text.substring(start, end), slot);
    slot++;
    start = end + 1;
  }
}
#endif

// 解析并应用轴向映射，形如 "x,-z,y"（逗号或空格分隔）
static void imuApplyMapText(const String& text) {
  int axis = 0;
  int i = 0;
  while (i < (int)text.length() && axis < 3) {
    int sign = 1;
    while (i < (int)text.length() && (text[i] == ' ' || text[i] == ',')) i++;
    if (i < (int)text.length() && (text[i] == '-' || text[i] == '+')) {
      if (text[i] == '-') sign = -1;
      i++;
    }
    if (i < (int)text.length()) {
      const char c = tolower(text[i]);
      const int src = (c == 'x') ? 0 : (c == 'y') ? 1 : (c == 'z') ? 2 : -1;
      if (src >= 0) {
        imuMap[axis] = src;
        imuMapSign[axis] = sign;
        axis++;
      }
      i++;
    }
  }
}
// ===== 震动马达硬件自测模式 =====
// 置 1 时：上电后马达持续以固定占空比振动（忽略按键触发），
// 用来单独验证"马达 / 接线 / PWM"是否正常。验证完请改回 0。
// 自测模式下如果 haptic_pin 没配置，就用这个引脚
#if !OPENFINGER_IMU_ONLY
uint8_t adcMask = DEFAULT_ADC_MASK;
#endif
String deviceRole = "unknown";
bool udpTargetValid = false;
bool adcStreaming = false;

uint32_t adcSeq = 0;
unsigned long lastAdcMs = 0;
bool trackingEnabledCached = true;
int trackingSwitchRawCached = HIGH;
unsigned long trackingSwitchLastEdgeMs = 0;
bool joystickSwPressedCached = false;
const unsigned long TRACKING_SWITCH_DEBOUNCE_MS = 35;
// GUI 侧心跳有效期是 4 s，1.5 s 给两倍余量，同时把每秒 1.2 KB 的 JSON 重建降到 0.67 次/秒。
const unsigned long HEARTBEAT_INTERVAL_MS = 1500;
// 待机功能已取消：设备连上 Wi-Fi 后始终按正常功率运行
const unsigned long STANDBY_HEARTBEAT_MS = 1500;
uint32_t lastHostUdpMs = 0;
bool hostActive = true;
const int BATTERY_SAMPLES = 4;

bool identifyActive = false;
bool identifyLedOn = false;
uint8_t identifyTogglesLeft = 0;
unsigned long identifyLastMs = 0;
const unsigned long IDENTIFY_INTERVAL_MS = 160;
unsigned long lastHeartbeatMs = 0;

static bool ledStateCached = false;
static bool ledStateKnown = false;

static void ledSet(bool on) {
  // 只在状态变化时真正写硬件。
  // 原来 loop() 每轮都调 ledSet(true)，S3 上等于每轮做一次 NeoPixel/RMT 发送，
  // 一秒几百轮纯属浪费，还会让灯在 RMT 抖动时闪一下。
  if (ledStateKnown && ledStateCached == on) {
    return;
  }
  ledStateKnown = true;
  ledStateCached = on;

#if OPENFINGER_LED_IS_NEOPIXEL
  if (on) neopixelWrite(OPENFINGER_LED_PIN, 0, 40, 0);
  else neopixelWrite(OPENFINGER_LED_PIN, 0, 0, 0);
#else
  bool level = on;
#if OPENFINGER_LED_ACTIVE_LOW
  level = !level;
#endif
  digitalWrite(OPENFINGER_LED_PIN, level ? HIGH : LOW);
#endif
}

static void ledInit() {
#if !OPENFINGER_LED_IS_NEOPIXEL
  pinMode(OPENFINGER_LED_PIN, OUTPUT);
#endif
  ledSet(false);
}

static void setConnectedLed() {
  ledSet(WiFi.status() == WL_CONNECTED);
}

static const char* trackingSwitchModeName() {
  switch (trackingSwitchMode) {
    case OPENFINGER_TRACKING_SWITCH_MODE_ACTIVE_HIGH_PULLDOWN:
      return "active_high_pulldown";
    case OPENFINGER_TRACKING_SWITCH_MODE_ACTIVE_LOW_PULLUP:
      return "active_low_pullup";
    default:
      return "disabled";
  }
}

static void recalculateAdcSchedule() {
  if (adcFps < 10) adcFps = 10;
  if (adcFps > 240) adcFps = 240;
  adcIntervalMs = max(1UL, 1000UL / adcFps);
}

static void trackingSwitchInit() {
  if (trackingSwitchPin < 0 || trackingSwitchMode == OPENFINGER_TRACKING_SWITCH_MODE_DISABLED) {
    trackingEnabledCached = true;
    return;
  }

  if (trackingSwitchMode == OPENFINGER_TRACKING_SWITCH_MODE_ACTIVE_HIGH_PULLDOWN) {
    pinMode(trackingSwitchPin, INPUT_PULLDOWN);
  } else if (trackingSwitchMode == OPENFINGER_TRACKING_SWITCH_MODE_ACTIVE_LOW_PULLUP) {
    pinMode(trackingSwitchPin, INPUT_PULLUP);
  } else {
    pinMode(trackingSwitchPin, INPUT);
  }

  trackingSwitchRawCached = digitalRead(trackingSwitchPin);
  trackingSwitchLastEdgeMs = millis();
}

static bool decodeTrackingEnabledFromLevel(int level) {
  if (trackingSwitchMode == OPENFINGER_TRACKING_SWITCH_MODE_ACTIVE_HIGH_PULLDOWN) {
    return level == HIGH;
  }
  if (trackingSwitchMode == OPENFINGER_TRACKING_SWITCH_MODE_ACTIVE_LOW_PULLUP) {
    return level == LOW;
  }
  return true;
}

static bool readTrackingEnabled() {
  if (trackingSwitchPin < 0 || trackingSwitchMode == OPENFINGER_TRACKING_SWITCH_MODE_DISABLED) {
    trackingEnabledCached = true;
    return true;
  }

  unsigned long now = millis();
  int level = digitalRead(trackingSwitchPin);
  if (level != trackingSwitchRawCached) {
    trackingSwitchRawCached = level;
    trackingSwitchLastEdgeMs = now;
  } else if (now - trackingSwitchLastEdgeMs >= TRACKING_SWITCH_DEBOUNCE_MS) {
    trackingEnabledCached = decodeTrackingEnabledFromLevel(level);
  }

  return trackingEnabledCached;
}

#if !OPENFINGER_IMU_ONLY
static void joystickSwitchInit() {
  if (joystickSwPin < 0) {
    joystickSwPressedCached = false;
    return;
  }

  pinMode(joystickSwPin, INPUT_PULLUP);
  joystickSwPressedCached = (digitalRead(joystickSwPin) == LOW);
}
#endif

static void batteryInit() {
  if (batteryChargePin >= 0) {
    pinMode(batteryChargePin, INPUT_PULLUP);
  }
}

static bool batteryTelemetryAvailable() {
  return batteryAdcPin >= 0;
}

// 采样一个通道并取平均。
// 换通道后的前几个读数丢掉（ADC 采样保持 + 外部源阻抗需要建立时间），之后连续采样再平均；
// 只丢 1 个样本时，相邻通道的残压会污染读数（中指夹在中间最明显）。
// 这里不再用 delayMicroseconds 忙等——analogRead 内部本身就会等转换完成，
// 原来每次采样后固定等 150 µs 是纯空转。
#if !OPENFINGER_IMU_ONLY
static int readAveragedAdc(int pin, int samples) {
  if (pin < 0 || samples <= 0) {
    return -1;
  }

  // 丢弃前 3 个样本：等采样保持电容把上一通道的残压泄放掉
  for (int k = 0; k < 3; k++) {
    (void)analogRead(pin);
  }

  // 多给一点建立时间（源阻抗 10k 级电位器 + 长线时尤其需要）
  delayMicroseconds(80);

  long sum = 0;
  for (int k = 0; k < samples; k++) {
    sum += analogRead(pin);
  }

  return (int)(sum / samples);
}
#endif  // !OPENFINGER_IMU_ONLY

static int readBatteryMillivolts() {
  if (!batteryTelemetryAvailable()) {
    return -1;
  }

  (void)analogReadMilliVolts(batteryAdcPin);

  long sum = 0;
  for (int i = 0; i < BATTERY_SAMPLES; i++) {
    sum += analogReadMilliVolts(batteryAdcPin);
  }

  float pinMillivolts = (float)sum / (float)BATTERY_SAMPLES;
  float batteryMillivolts = pinMillivolts * OPENFINGER_BATTERY_DIVIDER_RATIO;
  return (int)(batteryMillivolts + 0.5f);
}

static int batteryPercentFromMillivolts(int batteryMv) {
  if (batteryMv <= 0) {
    return -1;
  }

  const float voltage = (float)batteryMv / 1000.0f;
  const float span = OPENFINGER_BATTERY_FULL_VOLTAGE - OPENFINGER_BATTERY_EMPTY_VOLTAGE;
  if (span <= 0.01f) {
    return -1;
  }

  float normalized = (voltage - OPENFINGER_BATTERY_EMPTY_VOLTAGE) / span;
  if (normalized < 0.0f) normalized = 0.0f;
  if (normalized > 1.0f) normalized = 1.0f;
  return (int)(normalized * 100.0f + 0.5f);
}

static bool batteryChargingKnown() {
  return batteryChargePin >= 0;
}

static bool readBatteryCharging() {
  if (!batteryChargingKnown()) {
    return false;
  }

  int level = digitalRead(batteryChargePin);
#if OPENFINGER_BATTERY_CHARGE_ACTIVE_LOW
  return level == LOW;
#else
  return level == HIGH;
#endif
}

#if !OPENFINGER_IMU_ONLY
static int readJoystickSwitchFlag() {
  if (joystickSwPin < 0) {
    return -1;
  }

  joystickSwPressedCached = (digitalRead(joystickSwPin) == LOW);
  return joystickSwPressedCached ? 1 : 0;
}
#endif

static void startIdentifyBlink() {
  identifyActive = true;
  identifyLedOn = false;
  identifyTogglesLeft = 24;  // 12 flashes
  identifyLastMs = 0;
}

static void updateIdentifyBlink() {
  if (!identifyActive) return;

  unsigned long now = millis();
  if (identifyLastMs != 0 && now - identifyLastMs < IDENTIFY_INTERVAL_MS) return;

  identifyLastMs = now;
  identifyLedOn = !identifyLedOn;
  ledSet(identifyLedOn);

  if (identifyTogglesLeft > 0) identifyTogglesLeft--;

  if (identifyTogglesLeft == 0) {
    identifyActive = false;
    identifyLedOn = false;
    setConnectedLed();
  }
}

static int hexValue(char c) {
  if (c >= '0' && c <= '9') return c - '0';
  if (c >= 'a' && c <= 'f') return 10 + c - 'a';
  if (c >= 'A' && c <= 'F') return 10 + c - 'A';
  return -1;
}

static String hexDecode(const String& hex) {
  String out;
  out.reserve(hex.length() / 2);
  for (int i = 0; i + 1 < (int)hex.length(); i += 2) {
    int hi = hexValue(hex[i]);
    int lo = hexValue(hex[i + 1]);
    if (hi < 0 || lo < 0) continue;
    out += (char)((hi << 4) | lo);
  }
  return out;
}

static String urlDecode(const String& s) {
  String out;
  out.reserve(s.length());
  for (int i = 0; i < (int)s.length(); i++) {
    char c = s[i];
    if (c == '%' && i + 2 < (int)s.length()) {
      int hi = hexValue(s[i + 1]);
      int lo = hexValue(s[i + 2]);
      if (hi >= 0 && lo >= 0) {
        out += (char)((hi << 4) | lo);
        i += 2;
      } else {
        out += c;
      }
    } else if (c == '+') {
      out += ' ';
    } else {
      out += c;
    }
  }
  return out;
}

static String getParam(const String& query, const String& key) {
  String prefix = key + "=";
  int start = 0;

  while (start < (int)query.length()) {
    int end = query.indexOf('&', start);
    if (end < 0) end = query.length();

    String part = query.substring(start, end);
    if (part.startsWith(prefix)) {
      return urlDecode(part.substring(prefix.length()));
    }

    start = end + 1;
  }

  return "";
}

static String escapeJson(const String& s) {
  String out;
  out.reserve(s.length() + 8);
  for (int i = 0; i < (int)s.length(); i++) {
    char c = s[i];
    if (c == '\\') out += "\\\\";
    else if (c == '"') out += "\\\"";
    else if (c == '\n') out += "\\n";
    else if (c == '\r') out += "\\r";
    else if ((uint8_t)c < 0x20) out += "?";
    else out += c;
  }
  return out;
}

static int batteryMvCached = -1;
static unsigned long batterySampledAtMs = 0;
static const unsigned long BATTERY_SAMPLE_INTERVAL_MS = 2000;

// ---------------- 芯片内部温度 ----------------
// Arduino 的 temperatureRead() 固定用 TSENS_DAC_L2（-10~80℃）并且忽略返回码，
// 超过 80℃ 之后换算结果不可信（曾经显示过 120℃）。这里自己读：
//   1. 先用 L2 读，靠近上沿再切 L0（50~125℃）重读；
//   2. 检查 esp_err_t 和 NaN；
//   3. 结果超出 -20~125℃ 直接判为无效，上报 -1。
static bool readChipTempWithRange(temp_sensor_dac_offset_t offset, float* out_value) {
  if (out_value == nullptr) {
    return false;
  }

  temp_sensor_config_t cfg = TSENS_CONFIG_DEFAULT();
  cfg.dac_offset = offset;
  cfg.clk_div = 6;

  if (temp_sensor_set_config(cfg) != ESP_OK) {
    return false;
  }
  if (temp_sensor_start() != ESP_OK) {
    temp_sensor_stop();
    return false;
  }

  float value = NAN;
  const esp_err_t read_result = temp_sensor_read_celsius(&value);
  temp_sensor_stop();

  if (read_result != ESP_OK || isnan(value)) {
    return false;
  }

  *out_value = value;
  return true;
}

static int readChipTempC() {
  float value = 0.0f;
  if (!readChipTempWithRange(TSENS_DAC_L2, &value)) {
    return -1;
  }

  // L2 的量程是 -10~80℃，接近上沿时换到 L0（50~125℃，误差 <3℃）重读一次。
  if (value >= 75.0f) {
    float hot_value = 0.0f;
    if (readChipTempWithRange(TSENS_DAC_L0, &hot_value)) {
      value = hot_value;
    }
  }

  if (value < -20.0f || value > 125.0f) {
    return -1;
  }

  return (int)lroundf(value);
}

static String statusJson() {
  // 固定容量，避免 40 多次 += 触发反复 realloc（每秒一次心跳的话，堆很快就碎）。
  String json;
  json.reserve(1200);
  json = "{";
  // 状态序列化不再有副作用：tracking 用 loop() 维护的缓存值，
  // 电池最多 2 秒采样一次（原来每条状态都要做一轮 ADC 采样）。
  const bool trackingEnabled = trackingEnabledCached;
  if (batteryTelemetryAvailable()
      && (batterySampledAtMs == 0 || millis() - batterySampledAtMs >= BATTERY_SAMPLE_INTERVAL_MS)) {
    batteryMvCached = readBatteryMillivolts();
    batterySampledAtMs = millis();
  }
  const int batteryMv = batteryTelemetryAvailable() ? batteryMvCached : -1;
  int batteryPercent = batteryPercentFromMillivolts(batteryMv);
  bool hasBattery = batteryTelemetryAvailable() && batteryMv > 0;
  bool chargingKnown = batteryChargingKnown();
  bool charging = readBatteryCharging();
  json += "\"device\":\"" + escapeJson(deviceName) + "\"";
  json += ",\"state\":\"" + escapeJson(currentState) + "\"";
  json += ",\"message\":\"" + escapeJson(currentMessage) + "\"";
  json += ",\"mac\":\"" + WiFi.macAddress() + "\"";
  json += ",\"sta_ip\":\"" + WiFi.localIP().toString() + "\"";
  json += ",\"wifi_connected\":" + String(WiFi.status() == WL_CONNECTED ? "true" : "false");
  json += ",\"wifi_rssi\":" + String(WiFi.status() == WL_CONNECTED ? WiFi.RSSI() : 0);
  json += ",\"host_ip\":\"" + (udpTargetValid ? hostIp.toString() : String("")) + "\"";
  json += ",\"udp_port\":" + String(hostUdpPort);
#if !OPENFINGER_IMU_ONLY
  json += ",\"adc_mask\":" + String(adcMask);
#endif
  json += ",\"role\":\"" + escapeJson(deviceRole) + "\"";
  json += ",\"board_target\":\"" + String(OPENFINGER_BOARD_TARGET) + "\"";
  json += ",\"firmware_version\":\"" + escapeJson(String(OPENFINGER_FIRMWARE_VERSION)) + "\"";
#if OPENFINGER_IMU_ONLY
  // IMU 固件里真正决定数据上报频率的是 imuHz（见 imuNextMs 的调度），
  // adcFps 只用于电位器 ADC 的采样调度，在纯 IMU 固件里没有意义。
  // 之前这里统一上报 adcFps，于是界面显示的是设备里遗留的旧值（比如 90Hz），
  // 和用户实际设置的 imu_hz 对不上。
  // 注意：imu_hz 字段下面本来就有，这里只补 report_hz，不要重复输出。
  json += ",\"report_hz\":" + String(imuHz);
#else
  json += ",\"report_hz\":" + String(adcFps);
#endif
#if !OPENFINGER_IMU_ONLY
  json += ",\"thumb_pin\":" + String(adcPins[0]);
  json += ",\"index_pin\":" + String(adcPins[1]);
  json += ",\"middle_pin\":" + String(adcPins[2]);
  json += ",\"ring_pin\":" + String(adcPins[3]);
  json += ",\"pinky_pin\":" + String(adcPins[4]);
  json += ",\"haptic_pin\":" + String(hapticPin);
  json += ",\"haptic_duty\":" + String(hapticDuty);
  json += ",\"haptic_pulse_ms\":" + String(hapticPulseMs);
  json += ",\"button_system_pin\":" + String(buttonSystemPin);
  json += ",\"button_a_pin\":" + String(buttonAPin);
  json += ",\"button_b_pin\":" + String(buttonBPin);
#endif
  json += ",\"imu_present\":" + String(imuPresent ? "true" : "false");
  json += ",\"imu_chip_id\":" + String(imuChipId);
#if !OPENFINGER_IMU_ONLY
  json += ",\"imu_sda\":" + String(imuSdaPin);
  json += ",\"imu_scl\":" + String(imuSclPin);
#endif
  json += ",\"imu_hz\":" + String(imuHz);
  // 芯片内部温度（°C），-1 表示这次读数不可信
  json += ",\"chip_temp_c\":" + String(readChipTempC());
  json += ",\"host_active\":" + String(hostActive ? "true" : "false");
#if OPENFINGER_IMU_ONLY
  json += ",\"imu_only\":true";
  json += ",\"pot_only\":false";
  json += ",\"imu_sensors\":" + String(g_imuCount);
  json += ",\"imu_sda\":\"";
  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
    if (slot > 0) json += ",";
    json += String(g_imuSda[slot]);
  }
  json += "\"";
  json += ",\"imu_scl\":\"";
  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
    if (slot > 0) json += ",";
    json += String(g_imuScl[slot]);
  }
  json += "\"";
  json += ",\"imu_mux\":";
  json += String(g_tcaPresent ? "true" : "false");
  // 每颗 IMU 的连续读失败次数：>0 说明这根 I2C 链路当前有问题（线松、接触不良、干扰）
  json += ",\"imu_fail\":\"";
  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
    if (slot > 0) json += ",";
    json += String(g_imuFail[slot]);
  }
  json += "\"";
#else
  json += ",\"imu_only\":false";
  json += ",\"pot_only\":true";
#endif
#if OPENFINGER_IMU_ONLY
  // 纯 IMU 固件：6 颗各自的映射，用竖线分隔；imu_map 仍给第 0 颗做兼容
  json += ",\"imu_map\":\"" + imuSlotMapToText(0) + "\"";
  json += ",\"imu_map_list\":\"" + imuMapListToText() + "\"";
#else
  json += ",\"imu_map\":\"" + String(imuMapSign[0] < 0 ? "-" : "") + String((char)('x' + imuMap[0])) +
          "," + String(imuMapSign[1] < 0 ? "-" : "") + String((char)('x' + imuMap[1])) +
          "," + String(imuMapSign[2] < 0 ? "-" : "") + String((char)('x' + imuMap[2])) + "\"";
#endif
  json += ",\"tracking_enabled\":" + String(trackingEnabled ? "true" : "false");
  json += ",\"tracking_switch_pin\":" + String(trackingSwitchPin);
  json += ",\"tracking_switch_mode\":\"" + String(trackingSwitchModeName()) + "\"";
#if !OPENFINGER_IMU_ONLY
  json += ",\"joystick_vrx_pin\":" + String(joystickVrxPin);
  json += ",\"joystick_vry_pin\":" + String(joystickVryPin);
  json += ",\"joystick_sw_pin\":" + String(joystickSwPin);
#endif
  json += ",\"battery_adc_pin\":" + String(batteryAdcPin);
  json += ",\"battery_charge_pin\":" + String(batteryChargePin);
  json += ",\"protocol_version\":\"" + String(OPENFINGER_PROTOCOL_VERSION) + "\"";
#if OPENFINGER_IMU_ONLY
  json += ",\"capabilities\":\"imu_only,imu_pins,imu_map,battery_status\"";
#else
  json += ",\"capabilities\":\"runtime_pins,runtime_report_hz,joystick_gpio,joystick_runtime,finger_pins,battery_status\"";
#endif
  json += ",\"adc_streaming\":" + String(adcStreaming ? "true" : "false");
  json += ",\"battery_available\":" + String(hasBattery ? "true" : "false");
  json += ",\"battery_mv\":" + String(hasBattery ? batteryMv : -1);
  json += ",\"battery_percent\":" + String(hasBattery ? batteryPercent : -1);
  json += ",\"battery_charging_known\":" + String(chargingKnown ? "true" : "false");
  json += ",\"battery_charging\":" + String(charging ? "true" : "false");
  json += ",\"seq\":" + String(adcSeq);
  json += "}";
  return json;
}

static void printSerialStatus() {
  // 没连 Wi-Fi 时串口一直在刷 OFADC 帧，回复前先补一个换行，
  // 保证 "OFSTATUS {...}" 自己独占一行（否则会和数据帧粘在一起，主机解析不到）。
  Serial.print("\r\n");
  Serial.print("OFSTATUS ");
  Serial.println(statusJson());
  Serial.flush();
}

static void setStatus(const String& state, const String& message = "") {
  currentState = state;
  currentMessage = message;
  printSerialStatus();
}

static bool parseHostIp(const String& ipText) {
  if (ipText.length() == 0 || ipText == "auto") return false;

  IPAddress ip;
  if (!ip.fromString(ipText)) return false;

  hostIp = ip;
  udpTargetValid = true;
  return true;
}

static void resetHardwareConfigToDefaults() {
#if !OPENFINGER_IMU_ONLY
  for (int i = 0; i < 5; i++) {
    adcPins[i] = DEFAULT_ADC_PINS[i];
  }
  joystickVrxPin = DEFAULT_JOYSTICK_VRX_PIN;
  joystickVryPin = DEFAULT_JOYSTICK_VRY_PIN;
  joystickSwPin = DEFAULT_JOYSTICK_SW_PIN;
#endif

  trackingSwitchPin = DEFAULT_TRACKING_SWITCH_PIN;
  trackingSwitchMode = DEFAULT_TRACKING_SWITCH_MODE;
  batteryAdcPin = DEFAULT_BATTERY_ADC_PIN;
  batteryChargePin = DEFAULT_BATTERY_CHARGE_PIN;
  adcFps = DEFAULT_ADC_FPS;
  recalculateAdcSchedule();
}

static void saveRuntimeConfig() {
  prefs.begin("openfinger", false);
  prefs.putUShort("udp_port", hostUdpPort);
#if !OPENFINGER_IMU_ONLY
  prefs.putUChar("adc_mask", adcMask);
#endif
  if (udpTargetValid) {
    prefs.putString("host_ip", hostIp.toString());
  }
  prefs.putString("role", deviceRole);
  prefs.putInt("report_hz", (int)adcFps);
#if !OPENFINGER_IMU_ONLY
  prefs.putInt("thumb_pin", adcPins[0]);
  prefs.putInt("index_pin", adcPins[1]);
  prefs.putInt("middle_pin", adcPins[2]);
  prefs.putInt("ring_pin", adcPins[3]);
  prefs.putInt("pinky_pin", adcPins[4]);
  prefs.putInt("joystick_vrx", joystickVrxPin);
  prefs.putInt("joystick_vry", joystickVryPin);
  prefs.putInt("joystick_sw", joystickSwPin);
  prefs.putInt("button_system", buttonSystemPin);
  prefs.putInt("button_a", buttonAPin);
  prefs.putInt("button_b", buttonBPin);
  prefs.putInt("haptic_pin", hapticPin);
  prefs.putInt("haptic_duty", hapticDuty);
  prefs.putInt("haptic_pulse_ms", hapticPulseMs);
#endif
  prefs.putInt("tracking_pin", trackingSwitchPin);
  prefs.putInt("tracking_mode", trackingSwitchMode);
  prefs.putInt("battery_adc", batteryAdcPin);
  prefs.putInt("battery_charge", batteryChargePin);
  // IMU 配置必须在同一个已 begin 的 handle 里写。
  // 之前这些字段是在 applyAdcConfig 里、prefs 还没 begin 的时候 putString 的，
  // 写入被静默丢弃，于是重启后 NVS 里根本没有 imu_sda_list —— 表现在上层就是
  // "GUI 里配好了、刷写日志也打印了，但 IMU 页永远没数据"。
  prefs.putInt("imu_hz", (int)imuHz);
#if OPENFINGER_IMU_ONLY
  prefs.putString("imu_map", imuMapListToText());
#else
  prefs.putString("imu_map", imuMapToText());
#endif
#if OPENFINGER_IMU_ONLY
  prefs.putString("imu_sda_list", buildPinListText(g_imuSda, OPENFINGER_IMU_CHANNELS));
  prefs.putString("imu_scl_list", buildPinListText(g_imuScl, OPENFINGER_IMU_CHANNELS));
#endif
  prefs.end();
}

static void loadRuntimeConfig() {
  resetHardwareConfigToDefaults();
  prefs.begin("openfinger", true);
  hostUdpPort = prefs.getUShort("udp_port", 39001);
  String host = prefs.getString("host_ip", "");
  deviceRole = prefs.getString("role", "unknown");
  adcFps = (uint32_t)prefs.getInt("report_hz", (int)DEFAULT_ADC_FPS);
  trackingSwitchPin = prefs.getInt("tracking_pin", DEFAULT_TRACKING_SWITCH_PIN);
  trackingSwitchMode = prefs.getInt("tracking_mode", DEFAULT_TRACKING_SWITCH_MODE);
  batteryAdcPin = prefs.getInt("battery_adc", DEFAULT_BATTERY_ADC_PIN);
  batteryChargePin = prefs.getInt("battery_charge", DEFAULT_BATTERY_CHARGE_PIN);
#if !OPENFINGER_IMU_ONLY
  adcMask = prefs.getUChar("adc_mask", DEFAULT_ADC_MASK);
  adcPins[0] = prefs.getInt("thumb_pin", DEFAULT_ADC_PINS[0]);
  adcPins[1] = prefs.getInt("index_pin", DEFAULT_ADC_PINS[1]);
  adcPins[2] = prefs.getInt("middle_pin", DEFAULT_ADC_PINS[2]);
  adcPins[3] = prefs.getInt("ring_pin", DEFAULT_ADC_PINS[3]);
  adcPins[4] = prefs.getInt("pinky_pin", DEFAULT_ADC_PINS[4]);
  joystickVrxPin = prefs.getInt("joystick_vrx", DEFAULT_JOYSTICK_VRX_PIN);
  joystickVryPin = prefs.getInt("joystick_vry", DEFAULT_JOYSTICK_VRY_PIN);
  joystickSwPin = prefs.getInt("joystick_sw", DEFAULT_JOYSTICK_SW_PIN);
  buttonSystemPin = prefs.getInt("button_system", DEFAULT_BUTTON_SYSTEM_PIN);
  buttonAPin = prefs.getInt("button_a", DEFAULT_BUTTON_A_PIN);
  buttonBPin = prefs.getInt("button_b", DEFAULT_BUTTON_B_PIN);
  hapticPin = prefs.getInt("haptic_pin", -1);
#endif

  {
    String savedMap = prefs.getString("imu_map", "");
    if (savedMap.length() > 0) {
#if OPENFINGER_IMU_ONLY
      // 纯 IMU 固件：存的是 6 颗各自的映射（"a|b|c|d|e|f"）；
      // 老固件存的是单份 "x,y,z"，imuApplyMapListText 会把它当成 6 颗统一。
      imuApplyMapListText(savedMap);
#else
      imuApplyMapText(savedMap);
#endif
    }
  }

#if OPENFINGER_IMU_ONLY
  {
    String savedSda = prefs.getString("imu_sda_list", "");
    String savedScl = prefs.getString("imu_scl_list", "");
    if (savedSda.length() > 0) {
      parsePinList(savedSda, g_imuSda, OPENFINGER_IMU_CHANNELS);
    }
    if (savedScl.length() > 0) {
      parsePinList(savedScl, g_imuScl, OPENFINGER_IMU_CHANNELS);
    }
  }
#endif
#if !OPENFINGER_IMU_ONLY
  hapticDuty = prefs.getInt("haptic_duty", 255);
  hapticPulseMs = prefs.getInt("haptic_pulse_ms", 320);
  if (adcMask == 0) {
    adcMask = DEFAULT_ADC_MASK;
  }
#endif
  imuHz = prefs.getInt("imu_hz", imuHz);
  // 旧版本可能存过非法值；只接受当前支持的档位，其余回落到 50
  if (imuHz != 30 && imuHz != 50 && imuHz != 100) {
    imuHz = 50;
  }
  prefs.end();

  recalculateAdcSchedule();

  if (host.length()) {
    IPAddress ip;
    if (ip.fromString(host)) {
      hostIp = ip;
      udpTargetValid = true;
    }
  }
}

static bool applyAdcConfig(const String& query) {
  String host = getParam(query, "host_ip");
  String port = getParam(query, "udp_port");
  String role = getParam(query, "role");
  String reportHzText = getParam(query, "report_hz");
  String trackingPinText = getParam(query, "tracking_switch_pin");
  String trackingModeText = getParam(query, "tracking_switch_mode");
  String batteryAdcText = getParam(query, "battery_adc_pin");
  String batteryChargeText = getParam(query, "battery_charge_pin");
#if !OPENFINGER_IMU_ONLY
  String adcMaskText = getParam(query, "adc_mask");
  String thumbPinText = getParam(query, "thumb_pin");
  String indexPinText = getParam(query, "index_pin");
  String middlePinText = getParam(query, "middle_pin");
  String ringPinText = getParam(query, "ring_pin");
  String pinkyPinText = getParam(query, "pinky_pin");
  String joystickVrxText = getParam(query, "joystick_vrx_pin");
  String joystickVryText = getParam(query, "joystick_vry_pin");
  String joystickSwText = getParam(query, "joystick_sw_pin");
  String buttonSystemText = getParam(query, "button_system_pin");
  String buttonAText = getParam(query, "button_a_pin");
  String buttonBText = getParam(query, "button_b_pin");
  String hapticText = getParam(query, "haptic_pin");
  String hapticDutyText = getParam(query, "haptic_duty");
  String hapticPulseText = getParam(query, "haptic_pulse_ms");
  String hapticTestText = getParam(query, "haptic_test");
#endif
  String imuSdaText = getParam(query, "imu_sda");
  String imuSclText = getParam(query, "imu_scl");
  String imuHzText = getParam(query, "imu_hz");
  String imuSerialText = getParam(query, "imu_serial");
  String imuMapText = getParam(query, "imu_map");

  if (role.length() > 0) {
    role.toLowerCase();
    if (role == "left" || role == "right" || role == "unknown") {
      deviceRole = role;
    } else {
      setStatus("error", "Invalid role");
      return false;
    }
  }

  if (host.length() > 0) {
    if (!parseHostIp(host)) {
      setStatus("error", "Invalid host_ip; use a real LAN IP");
      return false;
    }
  }

  if (port.length() > 0) {
    int p = port.toInt();
    if (p > 0 && p < 65536) hostUdpPort = (uint16_t)p;
  }

  // adc_mask 以前根本没被解析，末尾还无条件把 mask 重置成 31，
  // 于是"只改 role"也会把用户屏蔽掉的通道重新打开。现在只有显式传了才改。
#if !OPENFINGER_IMU_ONLY
  if (adcMaskText.length() > 0) {
    int parsedMask = adcMaskText.toInt();
    if (parsedMask <= 0 || parsedMask > 0x1F) {
      setStatus("error", "Invalid adc_mask");
      return false;
    }
    adcMask = (uint8_t)parsedMask;
  }
#endif

  if (reportHzText.length() > 0) {
    int parsedReportHz = reportHzText.toInt();
    if (parsedReportHz < 10 || parsedReportHz > 240) {
      setStatus("error", "Invalid report_hz");
      return false;
    }
    adcFps = (uint32_t)parsedReportHz;
    recalculateAdcSchedule();
  }

  if (trackingPinText.length() > 0) trackingSwitchPin = trackingPinText.toInt();
  if (batteryAdcText.length() > 0) batteryAdcPin = batteryAdcText.toInt();
  if (batteryChargeText.length() > 0) batteryChargePin = batteryChargeText.toInt();
#if !OPENFINGER_IMU_ONLY
  if (thumbPinText.length() > 0) adcPins[0] = thumbPinText.toInt();
  if (indexPinText.length() > 0) adcPins[1] = indexPinText.toInt();
  if (middlePinText.length() > 0) adcPins[2] = middlePinText.toInt();
  if (ringPinText.length() > 0) adcPins[3] = ringPinText.toInt();
  if (pinkyPinText.length() > 0) adcPins[4] = pinkyPinText.toInt();
  if (joystickVrxText.length() > 0) joystickVrxPin = joystickVrxText.toInt();
  if (joystickVryText.length() > 0) joystickVryPin = joystickVryText.toInt();
  if (joystickSwText.length() > 0) joystickSwPin = joystickSwText.toInt();
  if (buttonSystemText.length() > 0) buttonSystemPin = buttonSystemText.toInt();
  if (buttonAText.length() > 0) buttonAPin = buttonAText.toInt();
  if (buttonBText.length() > 0) buttonBPin = buttonBText.toInt();
  if (hapticText.length() > 0) hapticPin = hapticText.toInt();
  if (hapticDutyText.length() > 0) hapticDuty = hapticDutyText.toInt();
  if (hapticPulseText.length() > 0) hapticPulseMs = hapticPulseText.toInt();
  if (hapticTestText.length() > 0 && hapticTestText.toInt() != 0) hapticTestRequested = true;
#endif

  bool imuConfigChanged = false;
  if (imuSdaText.length() > 0) { imuSdaPin = imuSdaText.toInt(); imuConfigChanged = true; }
  if (imuSclText.length() > 0) { imuSclPin = imuSclText.toInt(); imuConfigChanged = true; }
  if (imuHzText.length() > 0) {
    const int requestedHz = imuHzText.toInt();
    // IMU 固件支持的档位：30 / 50 / 100 Hz。
    // 30 Hz 显著降低 Wi-Fi 发射次数和软件 I2C 忙等占比，用于降温。
    if (requestedHz == 30 || requestedHz == 50 || requestedHz == 100) {
      imuHz = requestedHz;
    } else {
      setStatus("error", "imu_hz must be 30/50/100");
      return false;
    }
    imuConfigChanged = true;
  }
  if (imuSerialText.length() > 0) { imuSerialDebug = imuSerialText.toInt() != 0; }

  if (imuMapText.length() > 0) {
#if OPENFINGER_IMU_ONLY
    // 每次配置都会带上完整列表（"a|b|c|d|e|f"），直接整体覆盖。
    // 若只传了单份 "x,y,z"，则 6 颗统一成这一份。
    imuApplyMapListText(imuMapText);
#else
    imuApplyMapText(imuMapText);
#endif
    imuConfigChanged = true;
  }
#if OPENFINGER_IMU_ONLY
  // imu_sda / imu_scl 支持逗号列表：每颗 IMU 各自一对引脚。
  // 先解析到临时数组做冲突检查：IMU 走的是软件 I2C，和手指 ADC / 摇杆 / 马达 / 按键
  // 共用同一根 GPIO 时会互相破坏（IMU 不应答，手指读数也跟着乱），这种配置直接拒绝。
  {
    int candidateSda[OPENFINGER_IMU_CHANNELS];
    int candidateScl[OPENFINGER_IMU_CHANNELS];
    for (int i = 0; i < OPENFINGER_IMU_CHANNELS; i++) {
      candidateSda[i] = g_imuSda[i];
      candidateScl[i] = g_imuScl[i];
    }
    if (imuSdaText.length() > 0) {
      parsePinList(imuSdaText, candidateSda, OPENFINGER_IMU_CHANNELS);
    }
    if (imuSclText.length() > 0) {
      parsePinList(imuSclText, candidateScl, OPENFINGER_IMU_CHANNELS);
    }

    // 纯 IMU 固件里没有手指/摇杆/按键引脚，只需要保证 6 组 SDA/SCL 合法且互不重复。
    for (int slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
      const int sda = candidateSda[slot];
      const int scl = candidateScl[slot];
      if (sda < 0 && scl < 0) {
        continue;  // 该位置不启用
      }
      if (sda < 0 || scl < 0 || sda == scl) {
        setStatus("error", String("IMU slot") + slot + " needs a valid SDA/SCL pair");
        return false;
      }
      for (int other = 0; other < OPENFINGER_IMU_CHANNELS; other++) {
        if (other == slot) {
          continue;
        }
        const int otherSda = candidateSda[other];
        const int otherScl = candidateScl[other];
        if (sda == otherSda || sda == otherScl || scl == otherSda || scl == otherScl) {
          setStatus("error", String("IMU pin GPIO") + sda + "/" + scl + " is used twice");
          return false;
        }
      }
    }

    for (int i = 0; i < OPENFINGER_IMU_CHANNELS; i++) {
      g_imuSda[i] = candidateSda[i];
      g_imuScl[i] = candidateScl[i];
    }
    if (imuSdaText.length() > 0 || imuSclText.length() > 0) {
      imuConfigChanged = true;
    }
  }
#endif

  if (imuConfigChanged) {
#if OPENFINGER_IMU_ONLY
    imuOnlyInit();      // IMU 固件：按每颗自己的引脚重新初始化 6 路
    imuCalibrateBias(); // 重新初始化后陀螺零偏要重新标定，否则会带着旧偏移积分
#else
    imuApplyConfig();
#endif
  }
#if !OPENFINGER_IMU_ONLY
  if (hapticPin >= 0) {
    // 马达走 PWM：先归零占空比，实际输出的占空比在 driveHapticIfNeeded 里给
    pinMode(hapticPin, OUTPUT);
    analogWrite(hapticPin, 0);
  }
  buttonInit();
#endif

  if (trackingModeText.length() > 0) {
    trackingModeText.toLowerCase();
    if (trackingModeText == "disabled") {
      trackingSwitchMode = OPENFINGER_TRACKING_SWITCH_MODE_DISABLED;
    } else if (trackingModeText == "active_low_pullup") {
      trackingSwitchMode = OPENFINGER_TRACKING_SWITCH_MODE_ACTIVE_LOW_PULLUP;
    } else if (trackingModeText == "active_high_pulldown") {
      trackingSwitchMode = OPENFINGER_TRACKING_SWITCH_MODE_ACTIVE_HIGH_PULLDOWN;
    } else {
      setStatus("error", "Invalid tracking_switch_mode");
      return false;
    }
  }

  if (trackingSwitchPin < 0) {
    trackingSwitchMode = OPENFINGER_TRACKING_SWITCH_MODE_DISABLED;
  }

  trackingSwitchInit();
#if !OPENFINGER_IMU_ONLY
  joystickSwitchInit();
  buttonInit();
#endif
  batteryInit();

  adcStreaming = (WiFi.status() == WL_CONNECTED && udpTargetValid);
  saveRuntimeConfig();

  setStatus(adcStreaming ? "streaming" : "configured", "Device config updated");
  return true;
}

static void startWifiConnect(const String& ssid, const String& password) {
  pendingSSID = ssid;
  pendingPassword = password;

  if (pendingSSID.length() == 0) {
    setStatus("error", "SSID is empty");
    return;
  }

  adcStreaming = false;
  ledSet(false);

  lastSsid = ssid;
  lastPassword = password;
  wifiRetryCount = 0;
  nextWifiRetryMs = 0;

  WiFi.mode(WIFI_STA);
  WiFi.setSleep(false);
  // 重连由固件自己管（带退避），不交给 ESP-IDF 的自动重连，
  // 否则链路自己回来时固件状态机不知道，会一直停在 error。
  WiFi.setAutoReconnect(false);
  WiFi.disconnect(false, false);
  delay(100);

  setStatus("connecting", "Connecting to " + pendingSSID);
  WiFi.begin(pendingSSID.c_str(), pendingPassword.c_str());

  connectStartMs = millis();
  connectRequested = true;
}

static void processProvisionPayload(const String& query) {
  String ssid = getParam(query, "ssid");
  String password = getParam(query, "password");
  String save = getParam(query, "save");

  if (ssid.length() == 0) {
    setStatus("error", "Provision payload missing ssid");
    return;
  }

  if (!applyAdcConfig(query)) return;

  bool saveCreds = (save != "0");

  if (saveCreds) {
    // 立即持久化凭据。原实现只在关联成功后才写 NVS，一旦配网失败（例如填了 5G 的
    // SSID），设备会毫无痕迹地退回 waiting，用户完全看不出"其实没连上"，
    // 而 save=1 的语义本来就是"保存这次配置"。
    // 已经写过了，所以连接成功时不要再写一遍（避免无谓的 NVS 擦写）。
    prefs.begin("openfinger", false);
    prefs.putString("ssid", ssid);
    prefs.putString("password", password);
    prefs.end();
  }

  startWifiConnect(ssid, password);
}

#if !OPENFINGER_IMU_ONLY
static void driveHapticIfNeeded();

static void sendAdcFrame() {
  // 没连 Wi-Fi 时也要继续采样：数据帧从 USB 串口发给 GUI（校准页/设置页要用）
  const bool wifiReady = (WiFi.status() == WL_CONNECTED && udpTargetValid);

  unsigned long now = millis();
  if (now - lastAdcMs < adcIntervalMs) return;

  // 节拍按"上一拍 + 间隔"累加，采样耗时不再算进周期（原来每帧都要多花 8 ms，
  // 30 Hz 实际只有 ~28 Hz）。落后太多（例如刚重连）时直接对齐当前时间，不做补偿爆发。
  if (now - lastAdcMs > adcIntervalMs * 4UL) {
    lastAdcMs = now;
  } else {
    lastAdcMs += adcIntervalMs;
  }

  int raw[5] = {0, 0, 0, 0, 0};
  // trackingEnabledCached 在 loop() 里每轮都会刷新，这里不再重复读并改消抖状态。
  bool trackingEnabled = trackingEnabledCached;
  int joystickSwFlag = readJoystickSwitchFlag();

  for (int i = 0; i < 5; i++) {
    const int value = readAveragedAdc(adcPins[i], ADC_SAMPLES);
    raw[i] = value < 0 ? 0 : value;
  }

  const int joystickRawX = readAveragedAdc(joystickVrxPin, ADC_SAMPLES);
  const int joystickRawY = readAveragedAdc(joystickVryPin, ADC_SAMPLES);

  char packet[160];
  int len = snprintf(
    packet,
    sizeof(packet),
    "OFADC,%lu,%lu,%u,%d,%d,%d,%d,%d,%d,%d,%d,%d,%d\n",
    (unsigned long)adcSeq++,
    (unsigned long)now,
    (unsigned int)adcMask,
    raw[0], raw[1], raw[2], raw[3], raw[4],
    trackingEnabled ? 1 : 0,
    joystickRawX,
    joystickRawY,
    joystickSwFlag,
    readButtonFlags()
  );

  if (len > 0) {
    if (!wifiReady) {
      // 没连上 Wi-Fi：数据帧走 USB 串口
      Serial.print(packet);
      if (imuSerialDebug) {
        Serial.flush();
      }
    }

    driveHapticIfNeeded();
    if (wifiReady) {
      udp.beginPacket(hostIp, hostUdpPort);
      udp.write((const uint8_t*)packet, (size_t)len);
      udp.endPacket();
    }
  }
}
#endif  // !OPENFINGER_IMU_ONLY

static void sendHeartbeat(bool force = false) {
  if (WiFi.status() != WL_CONNECTED || !udpTargetValid) return;

  unsigned long now = millis();
  if (!force && (now - lastHeartbeatMs) < HEARTBEAT_INTERVAL_MS) return;
  lastHeartbeatMs = now;

  String payload = statusJson();
  String packet;
  packet.reserve(payload.length() + 8);
  packet = "OFHB ";
  packet += payload;
  packet += "\n";
  udp.beginPacket(hostIp, hostUdpPort);
  udp.write((const uint8_t*)packet.c_str(), packet.length());
  udp.endPacket();
}

// -------------------- Wi-Fi 链路状态机 --------------------
//
// 旧实现的问题：连接超时后只做一次 WiFi.disconnect()，connectRequested 清零，
// 状态永久停在 "error"；之后 ESP-IDF 自己把链路恢复回来，但固件这边没有任何代码
// 重新进入"已连接"分支 —— adcStreaming 一直是 false、state 一直是 error，
// 表现为"设备明明在发数据，GUI 显示 error"，而且只有重启（或再下发一次配置）
// 才会重新走 trySavedWifi() 复位。这里改成显式的链路状态机 + 退避重试。

static void scheduleWifiRetry() {
  // 1s → 2s → 4s → 8s 封顶，失败后快速重试，避免长时间连不上
  const uint8_t shift = wifiRetryCount > 3 ? 3 : wifiRetryCount;
  unsigned long backoff = 1000UL << shift;
  if (backoff > 8000UL) {
    backoff = 8000UL;
  }
  nextWifiRetryMs = millis() + backoff;
  if (wifiRetryCount < 5) {
    wifiRetryCount++;
  }
}

static void onWifiConnected() {
  connectRequested = false;
  wifiLinkUp = true;
  wifiRetryCount = 0;
  nextWifiRetryMs = 0;

  adcStreaming = udpTargetValid;
  ledSet(true);
  lastAdcMs = 0;
  lastHeartbeatMs = 0;
  setStatus(adcStreaming ? "connected_streaming" : "connected", "WiFi connected");
  sendHeartbeat(true);
}

static void onWifiDisconnected() {
  wifiLinkUp = false;
  adcStreaming = false;
  ledSet(false);
  setStatus("reconnecting", "WiFi link lost, retrying");
  scheduleWifiRetry();
}

static void handleWifiLink() {
  const bool linkUp = (WiFi.status() == WL_CONNECTED);

  if (connectRequested) {
    if (linkUp) {
      onWifiConnected();
      return;
    }

    if (millis() - connectStartMs > CONNECT_TIMEOUT_MS) {
      // 超时不是终态：清掉本次请求，退避后再试。
      connectRequested = false;
      adcStreaming = false;
      ledSet(false);
      WiFi.disconnect(false, false);
      scheduleWifiRetry();
      setStatus("reconnecting", "WiFi connect timeout, retrying");
    }
    return;
  }

  if (linkUp != wifiLinkUp) {
    if (linkUp) {
      onWifiConnected();
      return;
    }
    onWifiDisconnected();
  }

  if (!linkUp && lastSsid.length() > 0 && (long)(millis() - nextWifiRetryMs) >= 0) {
    // 连续失败后状态机可能卡住：先关射频、重新进入 STA 模式再连
    if (wifiRetryCount >= 2) {
      WiFi.disconnect(true, false);
      delay(120);
      WiFi.mode(WIFI_STA);
      WiFi.setSleep(false);
    }

    setStatus("connecting", "Reconnecting to " + lastSsid);
    WiFi.begin(lastSsid.c_str(), lastPassword.c_str());
    connectStartMs = millis();
    connectRequested = true;
  }
}

static String makeDeviceName() {
  uint64_t mac = ESP.getEfuseMac();
  char suffix[8];
  snprintf(suffix, sizeof(suffix), "%04X", (uint16_t)(mac & 0xFFFF));
  return String("openfinger-") + suffix;
}

// -------------------- USB Serial protocol --------------------
//
// Host -> Device:
//   OFHELLO
//   OFSTATUS
//   OFINFO
//   OFVERSION
//   OFIDENT
//   OFRESET
//   OFPROV ssid=...&password=...&save=1&host_ip=192.168.1.2&udp_port=39001&adc_mask=31&role=left
//   OFADC_CFG host_ip=192.168.1.2&udp_port=39001&adc_mask=31&role=left&joystick_vrx_pin=3&joystick_vry_pin=4&joystick_sw_pin=5
//
// Device -> Host:
//   OFSTATUS {json}
//
static void handleSerialLine(const String& rawLine, bool allowDestructive = true) {
  String line = rawLine;
  line.trim();
  if (line.length() == 0) return;

  if (line == "OFHELLO" || line == "OFSTATUS" || line == "OFINFO" || line == "OFVERSION") {
    printSerialStatus();
    return;
  }

  if (line == "OFIDENT") {
    startIdentifyBlink();
    setStatus("identify", "Blinking onboard LED");
    return;
  }

  if (line == "OFRESET") {
    // 只允许 USB 串口清配置。UDP 通道不设防的话，同网段任何人发一条 OFRESET
    // 就能把设备配置清空并重启。
    if (!allowDestructive) {
      setStatus("error", "OFRESET is serial-only");
      return;
    }

    prefs.begin("openfinger", false);
    prefs.clear();
    prefs.end();
    setStatus("resetting", "Saved config cleared, rebooting");
    delay(500);
    ESP.restart();
    return;
  }

  if (line.startsWith("OFPING")) {
    Serial.println("OFPONG");
    return;
  }

  if (line.startsWith("OFIMUSCAN")) {
    // 用法：OFIMUSCAN 1 2   （SDA SCL）
    int pins[2] = {-1, -1};
    int found = 0;
    {
      int i = 9;
      int count = 0;
      while (i < (int)line.length() && count < 2) {
        while (i < (int)line.length() && !isdigit(line[i])) i++;
        int value = 0;
        bool has = false;
        while (i < (int)line.length() && isdigit(line[i])) {
          value = value * 10 + (line[i] - '0');
          has = true;
          i++;
        }
        if (has) {
          pins[count++] = value;
        }
      }
      found = count;
    }

    if (found < 2) {
      Serial.println("OFIMUSCAN err: need 2 pins, e.g. OFIMUSCAN 1 2");
      return;
    }

    String out = "OFIMUSCAN sda=" + String(pins[0]) + " scl=" + String(pins[1]);
#if OPENFINGER_IMU_ONLY
    imuSoftScan(pins[0], pins[1], &out);
#else
    out += " (non-imu build)";
#endif
    Serial.println(out);
    return;
  }

  if (line.startsWith("OFIMUCAL")) {
#if OPENFINGER_IMU_ONLY
    imuCalibrateBias();
    Serial.println("OFIMUCAL done");
#else
    Serial.println("OFIMUCAL: 仅 IMU 固件支持");
#endif
    return;
  }

  if (line.startsWith("OFIMUHEX")) {
    // 连续 dump 五次 0x12~0x1D 原始字节 + PMU 状态，用于判断寄存器是否在变
    for (int round = 0; round < 5; round++) {
      Wire.end();
      delayMicroseconds(200);
      Wire.begin(imuSdaPin, imuSclPin, 50000);
      Wire.setTimeOut(80);

      uint8_t d[12];
      bool ok = imuReadRegsBytewise(0x12, d, 12);
      uint8_t pmu = 0;
      imuReadRegsBytewise(0x03, &pmu, 1);

      String hex = "";
      for (int i = 0; i < 12; i++) {
        if (d[i] < 0x10) hex += "0";
        hex += String(d[i], HEX);
        if (i != 11) hex += " ";
      }
      Serial.printf("OFIMUHEX r=%d ok=%d pmu=0x%02X %s\n", round, ok ? 1 : 0, pmu, hex.c_str());
      delay(120);
    }
    return;
  }

  if (line.startsWith("OFI2C")) {
    // 扫描 I2C 总线，打印有响应的地址 + 该地址 0x00/0x12 的读数，用于排查 BMI160 接线
    if (imuSdaPin < 0 || imuSclPin < 0) {
      Serial.println("OFI2C error: imu_sda/imu_scl not configured");
      return;
    }

    Wire.end();
    delay(5);
    pinMode(imuSdaPin, INPUT_PULLUP);
    pinMode(imuSclPin, INPUT_PULLUP);
    Wire.begin(imuSdaPin, imuSclPin, 50000);
    Wire.setTimeOut(50);
    delay(30);

    String out = "OFI2C {\"sda\":" + String(imuSdaPin) + ",\"scl\":" + String(imuSclPin) + ",\"found\":[";
    bool first = true;
    for (uint8_t addr = 0x08; addr < 0x78; addr++) {
      Wire.beginTransmission(addr);
      if (Wire.endTransmission(true) == 0) {
        uint8_t id00 = 0;
        uint8_t d12 = 0;
        Wire.beginTransmission(addr);
        Wire.write((uint8_t)0x00);
        if (Wire.endTransmission(true) == 0 && Wire.requestFrom((int)addr, 1) == 1) {
          id00 = (uint8_t)Wire.read();
        }
        Wire.beginTransmission(addr);
        Wire.write((uint8_t)0x12);
        if (Wire.endTransmission(true) == 0 && Wire.requestFrom((int)addr, 1) == 1) {
          d12 = (uint8_t)Wire.read();
        }
        if (!first) {
          out += ",";
        }
        first = false;
        out += "{\"addr\":" + String(addr) + ",\"reg00\":" + String(id00) + ",\"reg12\":" + String(d12) + "}";
      }
      delay(2);
    }
    out += "]}";
    Serial.println(out);
    imuPresent = false;   // 扫描后强制下次重新初始化
    return;
  }

  if (line.startsWith("OFSCAN")) {
    // 扫描附近 Wi-Fi，打印 SSID / RSSI / 信道，用于判断"连不上"是不是信号问题
    const int16_t found = WiFi.scanNetworks();
    String out = "OFSCAN {\"count\":" + String(found) + ",\"nets\":[";
    for (int16_t i = 0; i < found; i++) {
      if (i > 0) out += ",";
      String ssid = WiFi.SSID(i);
      ssid.replace("\\", "\\\\");
      ssid.replace("\"", "\\\"");
      String bssid = WiFi.BSSIDstr(i);
      out += "{\"ssid\":\"" + ssid + "\",\"bssid\":\"" + bssid + "\",\"rssi\":" + String(WiFi.RSSI(i)) +
             ",\"ch\":" + String(WiFi.channel(i)) + ",\"enc\":" + String((int)WiFi.encryptionType(i)) + "}";
    }
    out += "]}";
    Serial.println(out);
    return;
  }

  if (line.startsWith("OFPROV ")) {
    processProvisionPayload(line.substring(7));
    return;
  }

  if (line.startsWith("OFADC_CFG ")) {
    applyAdcConfig(line.substring(10));
    return;
  }

  setStatus("error", "Unknown serial command");
}

static void pollSerial() {
  while (Serial.available() > 0) {
    char c = (char)Serial.read();
    if (c == '\n' || c == '\r') {
      if (serialLine.length() > 0) {
        handleSerialLine(serialLine);
        serialLine = "";
      }
    } else {
      if (serialLine.length() < 1024) {
        serialLine += c;
      } else {
        serialLine = "";
        setStatus("error", "Serial command too long");
      }
    }
  }
}

static void trySavedWifi() {
  prefs.begin("openfinger", true);
  String ssid = prefs.getString("ssid", "");
  String password = prefs.getString("password", "");
  prefs.end();

  if (ssid.length() > 0 && udpTargetValid) {
    startWifiConnect(ssid, password);
  } else {
    setStatus("waiting", "Waiting for USB provisioning");
  }
}

// ================= BMI160（I2C） =================
static bool imuWriteReg(uint8_t reg, uint8_t value) {
  Wire.beginTransmission(imuAddress);
  Wire.write(reg);
  Wire.write(value);
  return Wire.endTransmission() == 0;
}

static bool imuReadRegs(uint8_t reg, uint8_t* buffer, size_t length) {
  Wire.beginTransmission(imuAddress);
  Wire.write(reg);
  if (Wire.endTransmission(true) != 0) {   // 用 STOP + 重新 START，兼容性更好
    return false;
  }
  delayMicroseconds(300);
  const size_t received = Wire.requestFrom((int)imuAddress, (int)length);
  if (received != length) {
    return false;
  }
  for (size_t i = 0; i < length; i++) {
    buffer[i] = (uint8_t)Wire.read();
  }
  return true;
}

// 逐个寄存器读：burst 读在弱上拉/长线时容易超时，逐字节更稳
static bool imuReadRegsBytewise(uint8_t startReg, uint8_t* buffer, size_t length) {
  for (size_t i = 0; i < length; i++) {
    Wire.beginTransmission(imuAddress);
    Wire.write((uint8_t)(startReg + i));
    if (Wire.endTransmission(true) != 0) {
      return false;
    }
    delayMicroseconds(300);
    if (Wire.requestFrom((int)imuAddress, 1) != 1) {
      return false;
    }
    buffer[i] = (uint8_t)Wire.read();
    delayMicroseconds(200);
  }
  return true;
}

static uint8_t imuReadChipId(uint8_t address) {
  Wire.beginTransmission(address);
  Wire.write((uint8_t)0x00);
  if (Wire.endTransmission(true) != 0) {
    return 0;
  }
  delayMicroseconds(300);
  if (Wire.requestFrom((int)address, 1) != 1) {
    return 0;
  }
  return (uint8_t)Wire.read();
}

// 初始化 BMI160：软复位 → 量程/带宽 → 进入 normal 模式
static bool bmi160Begin() {
  imuPresent = false;
  imuChipId = 0;

  if (imuSdaPin < 0 || imuSclPin < 0) {
    return false;
  }

  // 400kHz 在弱上拉 / 长杜邦线上会出现 ESP_ERR_TIMEOUT(263)，降到 100kHz 更稳
  Wire.end();
  delay(5);

  // 很多 BMI160 小板没焊上拉，靠芯片内部上拉先顶一下；速率降到 50kHz 提高容错
  pinMode(imuSdaPin, INPUT_PULLUP);
  pinMode(imuSclPin, INPUT_PULLUP);

  Wire.begin(imuSdaPin, imuSclPin, 50000);
  Wire.setTimeOut(150);
  delay(30);

  // BMI160 的 I2C 地址由 SDO 决定：0x68 / 0x69
  // 上电/软复位期间读回 0x00 属正常，重试几次再判定
  uint8_t chip = 0;
  for (int attempt = 0; attempt < 5 && chip != 0xD1; attempt++) {
    imuAddress = 0x68;
    chip = imuReadChipId(imuAddress);
    if (chip != 0xD1) {
      imuAddress = 0x69;
      chip = imuReadChipId(imuAddress);
    }

    if (chip != 0xD1) {
      delay(60);
    }
  }

  if (chip != 0xD1) {
    imuChipId = chip;
    Serial.printf("BMI160 not found (chip id 0x%02X)\n", chip);
    return false;
  }

  imuChipId = chip;

  // 注意：BMI160 的配置写入在部分模块上会让总线卡死（扫描能读、写入后读不动）。
  // 先走"最小初始化"：软复位后直接开始读数据，读通再逐步加配置。
  imuWriteReg(0x7E, 0xB6);   // soft reset
  delay(120);

  // 重新打开总线：软复位后 ESP32 的 I2C 外设偶尔需要重建
  Wire.end();
  delay(5);
  pinMode(imuSdaPin, INPUT_PULLUP);
  pinMode(imuSclPin, INPUT_PULLUP);
  Wire.begin(imuSdaPin, imuSclPin, 50000);
  Wire.setTimeOut(150);
  delay(30);

  // 量程 / 输出速率（BMI160 要求在 suspend 下写这些）
  imuWriteReg(0x41, 0x00);   // ACC_RANGE = ±2g
  imuWriteReg(0x43, 0x00);   // GYR_RANGE = ±2000 dps
  imuWriteReg(0x40, 0x28);   // ACC_CONF  = 100Hz, normal
  imuWriteReg(0x42, 0x28);   // GYR_CONF  = 100Hz, normal
  delay(5);

  // 进入 normal 模式（命令寄存器 0x7E）
  imuWriteReg(0x7E, 0x11);   // 加速度计 normal
  delay(50);
  imuWriteReg(0x7E, 0x15);   // 陀螺仪 normal
  delay(80);

  // 写配置后再次重建总线，避免总线被写操作卡住
  Wire.end();
  delay(5);
  Wire.begin(imuSdaPin, imuSclPin, 50000);
  Wire.setTimeOut(80);
  delay(10);

  imuPresent = true;
  imuNextMs = 0;

  // 回读关键寄存器，确认配置真的写进去了
  uint8_t rb[4] = {0, 0, 0, 0};
  imuReadRegsBytewise(0x40, rb, 4);   // 0x40 ACC_CONF, 0x41 ACC_RANGE, 0x42 GYR_CONF, 0x43 GYR_RANGE
  uint8_t pmu = 0;
  imuReadRegsBytewise(0x03, &pmu, 1); // 0x03 PMU_STATUS: [3:2] gyro, [1:0] accel (0=suspend,1=normal)
  Serial.printf("BMI160 ready addr=0x%02X sda=%d scl=%d hz=%d cfg=[%02X %02X %02X %02X] pmu=0x%02X\n",
                imuAddress, imuSdaPin, imuSclPin, imuHz, rb[0], rb[1], rb[2], rb[3], pmu);
  return true;
}

static void imuApplyConfig() {
  static int lastSda = -2;
  static int lastScl = -2;

  if (imuSdaPin < 0 || imuSclPin < 0) {
    imuPresent = false;
    lastSda = -2;
    lastScl = -2;
    return;
  }

  // 引脚没变且已经识别到，就不重新初始化（避免把已就绪的传感器又软复位掉）
  if (imuPresent && imuSdaPin == lastSda && imuSclPin == lastScl) {
    return;
  }

  lastSda = imuSdaPin;
  lastScl = imuSclPin;
  bmi160Begin();
}

// 读取一帧并上报：OFIMU,序号,毫秒,ax,ay,az(mg),gx,gy,gz(0.001 dps)
static void pollImu() {
  if (!imuPresent) {
    return;
  }

  const uint32_t now = millis();
  if ((int32_t)(now - imuNextMs) < 0) {
    return;
  }
  imuNextMs = now + (uint32_t)(1000 / (imuHz > 0 ? imuHz : 50));

  // 这个模块在跑起 ADC/UDP 之后，长连接 I2C 会超时；每帧重建总线最稳（扫描路径验证过）
  Wire.end();
  delayMicroseconds(200);
  Wire.begin(imuSdaPin, imuSclPin, 50000);
  Wire.setTimeOut(80);

  uint8_t raw[12];
  // 加速度和陀螺分成两次独立读取：一次读 12 字节在这条总线上后半段会错位
  bool readOk = imuReadRegsBytewise(0x12, raw, 6);
  if (readOk) {
    delayMicroseconds(400);
    // BMI160 的陀螺仪数据在 0x0C~0x11（不是 0x18，0x18 附近是别的寄存器/计数器）
    readOk = imuReadRegsBytewise(0x0C, raw + 6, 6);
  }

  if (!readOk) {
    static uint32_t readFailCount = 0;
    static uint32_t consecutiveFail = 0;
    readFailCount++;
    consecutiveFail++;

    if ((readFailCount % 50) == 1) {
      Serial.printf("IMU read failed (%lu times)\n", (unsigned long)readFailCount);
    }

    // 连续失败说明 I2C 总线/芯片状态卡住了：直接整条总线重来（扫描时这招有效）
    if (consecutiveFail >= 3) {
      consecutiveFail = 0;
      Serial.println("IMU: re-initialising bus");
      bmi160Begin();
    }
    return;
  }

  const int16_t ax = (int16_t)((raw[1] << 8) | raw[0]);
  const int16_t ay = (int16_t)((raw[3] << 8) | raw[2]);
  const int16_t az = (int16_t)((raw[5] << 8) | raw[4]);
  const int16_t gx = (int16_t)((raw[7] << 8) | raw[6]);
  const int16_t gy = (int16_t)((raw[9] << 8) | raw[8]);
  const int16_t gz = (int16_t)((raw[11] << 8) | raw[10]);

  // ±2g -> 16384 LSB/g；±2000dps -> 16.4 LSB/(°/s)
  const long rawAcc[3] = { ax, ay, az };
  const long rawGyr[3] = { gx, gy, gz };

  long axMg = 0, ayMg = 0, azMg = 0, gxMdps = 0, gyMdps = 0, gzMdps = 0;
  long* outAcc[3] = { &axMg, &ayMg, &azMg };
  long* outGyr[3] = { &gxMdps, &gyMdps, &gzMdps };

  for (int i = 0; i < 3; i++) {
    const int src = (imuMap[i] >= 0 && imuMap[i] <= 2) ? imuMap[i] : i;
    const long sign = (imuMapSign[i] < 0) ? -1 : 1;
    *outAcc[i] = sign * rawAcc[src] * 1000L / 16384L;
    *outGyr[i] = sign * rawGyr[src] * 10000L / 164L;
  }

  char packet[128];
  const int len = snprintf(
      packet, sizeof(packet), "OFIMU,%lu,%lu,%ld,%ld,%ld,%ld,%ld,%ld\n",
      (unsigned long)imuSeq++,
      (unsigned long)now,
      axMg, ayMg, azMg,
      gxMdps, gyMdps, gzMdps);

  if (len > 0 && WiFi.status() == WL_CONNECTED && udpTargetValid) {
    udp.beginPacket(hostIp, hostUdpPort);
    udp.write((const uint8_t*)packet, (size_t)len);
    udp.endPacket();
  }

  if (imuSerialDebug) {
    Serial.print(packet);
  }
}

// ================= 纯 IMU 模式：6 颗 BMI160（软件 I2C，各自引脚） =================
#if OPENFINGER_IMU_ONLY

// slot: 0=手背, 1=拇指, 2=食指, 3=中指, 4=无名指, 5=小指
struct ImuAxisState {
  bool present = false;
  uint8_t addr = 0x68;
  int sda = -1;
  int scl = -1;
  float roll = 0.0f, pitch = 0.0f, yaw = 0.0f;
  float qw = 1.0f, qx = 0.0f, qy = 0.0f, qz = 0.0f;
  // 最近一帧映射后的角速度（rad/s，已减零偏）与加速度向量（g），随 OFQ 上报。
  // 新算法完全不用姿态四元数：陀螺仪投影到关节轴积分出弯曲度，
  // 加速度计重力方向给出相对手背的倾斜度并用于校正积分漂移。
  float gxOut = 0.0f, gyOut = 0.0f, gzOut = 0.0f;
  float axOut = 0.0f, ayOut = 0.0f, azOut = 0.0f, accMagOut = 0.0f;
  bool fresh = false;
  float gbias[3] = {0.0f, 0.0f, 0.0f};
  uint32_t lastMs = 0;
  uint32_t lastMicros = 0;   // 融合用微秒计时，比 millis 更稳
  uint32_t failCount = 0;
  uint16_t stillCount = 0;   // 连续静止采样数，用于运行时重标零偏（温漂）
};

static ImuAxisState g_imu[OPENFINGER_IMU_CHANNELS];
int g_imuCount = 0;
bool g_tcaPresent = false;
int g_imuSda[OPENFINGER_IMU_CHANNELS] = {-1, -1, -1, -1, -1, -1};
int g_imuScl[OPENFINGER_IMU_CHANNELS] = {-1, -1, -1, -1, -1, -1};
uint32_t g_imuFail[OPENFINGER_IMU_CHANNELS] = {0, 0, 0, 0, 0, 0};
static uint32_t g_qSeq = 0;
static uint32_t g_qNextMs = 0;

// ---------------- 软件 I2C（任意 GPIO，约 120kHz） ----------------
static inline void si2cDelay() { delayMicroseconds(4); }

static inline void sdaHigh(int pin) { pinMode(pin, INPUT_PULLUP); }
static inline void sdaLow(int pin) { digitalWrite(pin, LOW); pinMode(pin, OUTPUT); }

// SCL 只由主机驱动、从不回读，所以方向在事务开始时设一次就够了。
// 原来每个 bit 都要 pinMode 两次，ESP32 上一次 pinMode 约 4us，
// 6 颗 IMU × 126 bit × 2 次 = 1512 次，是循环跑不满 50Hz 的主要开销。
static inline void sclLow(int pin) { digitalWrite(pin, LOW); }
static inline void sclHigh(int pin) { digitalWrite(pin, HIGH); }

// 每个事务开始前统一把 SCL 设成输出
static inline void si2cPrepareScl(int scl) {
  digitalWrite(scl, HIGH);
  pinMode(scl, OUTPUT);
}

static void si2cStart(int sda, int scl) {
  si2cPrepareScl(scl);
  sdaHigh(sda);
  sclHigh(scl);
  si2cDelay();
  sdaLow(sda);
  si2cDelay();
  sclLow(scl);
  si2cDelay();
}

static void si2cStop(int sda, int scl) {
  sdaLow(sda);
  si2cDelay();
  sclHigh(scl);
  si2cDelay();
  sdaHigh(sda);
  si2cDelay();
}

// 返回 true 表示从机 ACK
static bool si2cWriteByte(int sda, int scl, uint8_t value) {
  for (int bit = 7; bit >= 0; bit--) {
    if ((value >> bit) & 1) {
      sdaHigh(sda);
    } else {
      sdaLow(sda);
    }
    si2cDelay();
    sclHigh(scl);
    si2cDelay();
    sclLow(scl);
  }

  sdaHigh(sda);      // 释放 SDA，让从机拉低表示 ACK
  si2cDelay();
  sclHigh(scl);
  si2cDelay();
  const bool ack = (digitalRead(sda) == 0);
  sclLow(scl);
  si2cDelay();
  return ack;
}

static uint8_t si2cReadByte(int sda, int scl, bool sendAck) {
  uint8_t value = 0;
  sdaHigh(sda);

  for (int bit = 7; bit >= 0; bit--) {
    si2cDelay();
    sclHigh(scl);
    si2cDelay();
    if (digitalRead(sda)) {
      value |= (uint8_t)(1u << bit);
    }
    sclLow(scl);
  }

  // 主机 ACK / NACK
  if (sendAck) {
    sdaLow(sda);
  } else {
    sdaHigh(sda);
  }
  si2cDelay();
  sclHigh(scl);
  si2cDelay();
  sclLow(scl);
  si2cDelay();
  sdaHigh(sda);
  return value;
}

static void si2cUnlockBus(int sda, int scl) {
  // 从机可能把 SDA 拉死在低电平：先释放 SDA，再补 9 个时钟把它顶出当前字节，
  // 最后补一个 STOP。少了 si2cPrepareScl，sclLow/sclHigh 只是改电平、引脚不是输出，
  // 总线就永远解不开。
  si2cPrepareScl(scl);
  sdaHigh(sda);
  for (int i = 0; i < 9; i++) {
    sclLow(scl);
    si2cDelay();
    sclHigh(scl);
    si2cDelay();
  }
  si2cStop(sda, scl);
}

static bool si2cReadRegs(int sda, int scl, uint8_t addr, uint8_t reg, uint8_t* buffer, size_t length) {
  si2cStart(sda, scl);
  if (!si2cWriteByte(sda, scl, (uint8_t)(addr << 1))) {
    si2cStop(sda, scl);
    return false;
  }
  if (!si2cWriteByte(sda, scl, reg)) {
    si2cStop(sda, scl);
    return false;
  }

  si2cStart(sda, scl);   // 重复起始
  if (!si2cWriteByte(sda, scl, (uint8_t)((addr << 1) | 1))) {
    si2cStop(sda, scl);
    return false;
  }

  for (size_t i = 0; i < length; i++) {
    buffer[i] = si2cReadByte(sda, scl, i + 1 < length);
  }

  si2cStop(sda, scl);
  return true;
}

static bool si2cWriteReg(int sda, int scl, uint8_t addr, uint8_t reg, uint8_t value) {
  si2cStart(sda, scl);
  if (!si2cWriteByte(sda, scl, (uint8_t)(addr << 1))) {
    si2cStop(sda, scl);
    return false;
  }
  if (!si2cWriteByte(sda, scl, reg)) {
    si2cStop(sda, scl);
    return false;
  }
  const bool ok = si2cWriteByte(sda, scl, value);
  si2cStop(sda, scl);
  return ok;
}

// ---------------- 姿态融合（Mahony 四元数） ----------------
// 全程用四元数，不经过欧拉角：手指弯到 90° 附近也不会 gimbal lock。
// 陀螺积分 + 加速度计重力修正；加速度计权重按 |a| 偏离 1g 的程度自适应，
// 快速运动时线性加速度很大，就基本信任陀螺。
static void attitudeUpdate(ImuAxisState* s, float ax, float ay, float az,
                           float gx, float gy, float gz, float dt) {
  if (dt <= 0.0f || dt > 0.2f) {
    return;
  }

  const float accNorm = sqrtf(ax * ax + ay * ay + az * az);

  float trust = 0.0f;
  if (accNorm > 0.2f) {
    trust = 1.0f - fabsf(accNorm - 1.0f) * 2.0f;
    if (trust < 0.0f) trust = 0.0f;
    if (trust > 1.0f) trust = 1.0f;
  }

  const float qw = s->qw;
  const float qx = s->qx;
  const float qy = s->qy;
  const float qz = s->qz;

  // 当前四元数预测的重力方向（机体系，Mahony 里取一半）
  const float halfVx = qx * qz - qw * qy;
  const float halfVy = qw * qx + qy * qz;
  const float halfVz = qw * qw - 0.5f + qz * qz;

  float halfEx = 0.0f;
  float halfEy = 0.0f;
  float halfEz = 0.0f;
  if (trust > 0.0f) {
    const float nx = ax / accNorm;
    const float ny = ay / accNorm;
    const float nz = az / accNorm;
    halfEx = ny * halfVz - nz * halfVy;
    halfEy = nz * halfVx - nx * halfVz;
    halfEz = nx * halfVy - ny * halfVx;
  }

  // 增益 4.0：静止时约 2.4 秒收敛到 1° 以内，再大就会把加速度计噪声带进来
  const float kp = 4.0f * trust;
  const float gxCorrected = gx + kp * halfEx;
  const float gyCorrected = gy + kp * halfEy;
  const float gzCorrected = gz + kp * halfEz;

  // q += 0.5 * q ⊗ (0, ω) * dt
  const float halfDt = 0.5f * dt;
  s->qw += (-qx * gxCorrected - qy * gyCorrected - qz * gzCorrected) * halfDt;
  s->qx += (qw * gxCorrected + qy * gzCorrected - qz * gyCorrected) * halfDt;
  s->qy += (qw * gyCorrected + qz * gxCorrected - qx * gzCorrected) * halfDt;
  s->qz += (qw * gzCorrected + qx * gyCorrected - qy * gxCorrected) * halfDt;

  const float norm = sqrtf(s->qw * s->qw + s->qx * s->qx + s->qy * s->qy + s->qz * s->qz);
  if (norm > 1e-6f) {
    const float inv = 1.0f / norm;
    s->qw *= inv;
    s->qx *= inv;
    s->qy *= inv;
    s->qz *= inv;
  } else {
    s->qw = 1.0f;
    s->qx = s->qy = s->qz = 0.0f;
  }
}

// ---------------- 初始化 / 采样 ----------------
static bool imuInitSlot(uint8_t slot) {
  ImuAxisState* s = &g_imu[slot];

  // 重新初始化时要把已融合的姿态和零偏保留下来。
  // 软复位只能重置芯片寄存器，物理姿态并没有改变；
  // 如果把四元数清成单位四元数，yaw 会立刻归零（它不可观测，全靠积分维持），
  // 于是 rel = conj(手背) ⊗ 手指 会出现一个巨大的整体偏移 ——
  // 表现为"手指伸直却显示弯曲"。手背那颗被重置时，五根手指会一起偏。
  const bool hadPose = s->present;
  const float keepW = s->qw;
  const float keepX = s->qx;
  const float keepY = s->qy;
  const float keepZ = s->qz;
  const float keepBiasX = s->gbias[0];
  const float keepBiasY = s->gbias[1];
  const float keepBiasZ = s->gbias[2];

  s->present = false;
  s->sda = g_imuSda[slot];
  s->scl = g_imuScl[slot];

  if (s->sda < 0 || s->scl < 0 || s->sda == s->scl) {
    return false;
  }

  pinMode(s->sda, INPUT_PULLUP);
  pinMode(s->scl, INPUT_PULLUP);
  delayMicroseconds(300);
  si2cUnlockBus(s->sda, s->scl);

  uint8_t chip = 0;
  uint8_t addr = 0x68;
  for (int attempt = 0; attempt < 3 && chip != 0xD1; attempt++) {
    uint8_t id = 0;
    if (si2cReadRegs(s->sda, s->scl, 0x68, 0x00, &id, 1) && id == 0xD1) {
      chip = id; addr = 0x68;
      break;
    }
    if (si2cReadRegs(s->sda, s->scl, 0x69, 0x00, &id, 1) && id == 0xD1) {
      chip = id; addr = 0x69;
      break;
    }
    delay(15);
  }

  if (chip != 0xD1) {
    Serial.printf("IMU: slot%d no answer (sda=%d scl=%d)\n", slot, s->sda, s->scl);
    return false;
  }

  s->addr = addr;
  si2cWriteReg(s->sda, s->scl, addr, 0x7E, 0xB6);   // soft reset
  delay(50);

  si2cWriteReg(s->sda, s->scl, addr, 0x41, 0x00);   // ±2g
  si2cWriteReg(s->sda, s->scl, addr, 0x43, 0x00);   // ±2000 dps
  si2cWriteReg(s->sda, s->scl, addr, 0x40, 0x28);   // 100Hz normal
  si2cWriteReg(s->sda, s->scl, addr, 0x42, 0x28);
  delay(5);
  si2cWriteReg(s->sda, s->scl, addr, 0x7E, 0x11);   // accel normal
  delay(35);
  si2cWriteReg(s->sda, s->scl, addr, 0x7E, 0x15);   // gyro normal
  delay(45);

  s->present = true;
  s->roll = s->pitch = s->yaw = 0.0f;

  if (hadPose) {
    // 保留原姿态与零偏：重新配置寄存器不该改变融合状态
    s->qw = keepW;
    s->qx = keepX;
    s->qy = keepY;
    s->qz = keepZ;
    s->gbias[0] = keepBiasX;
    s->gbias[1] = keepBiasY;
    s->gbias[2] = keepBiasZ;
  } else {
    // 首次上电：从单位四元数开始，由加速度计收敛 roll/pitch
    s->qw = 1.0f;
    s->qx = 0.0f;
    s->qy = 0.0f;
    s->qz = 0.0f;
  }

  s->lastMs = millis();
  s->lastMicros = micros();
  s->failCount = 0;
  Serial.printf("IMU: slot%d ready (sda=%d scl=%d addr=0x%02X)\n", slot, s->sda, s->scl, s->addr);
  return true;
}

static void imuOnlyInit() {
  g_imuCount = 0;

  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
    if (g_imuSda[slot] < 0 || g_imuScl[slot] < 0) {
      g_imu[slot].present = false;
      continue;
    }
    if (imuInitSlot(slot)) {
      g_imuCount++;
    }
  }

  Serial.printf("IMU: %d sensor(s) ready\n", g_imuCount);
}

static void imuUpdateSlot(uint8_t slot) {
  ImuAxisState* s = &g_imu[slot];
  if (!s->present) {
    return;
  }

  // 0x0C~0x17 一次读完：前 6 字节陀螺，后 6 字节加速度
  uint8_t raw[12];
  if (!si2cReadRegs(s->sda, s->scl, s->addr, 0x0C, raw, 12)) {
    s->failCount++;
    g_imuFail[slot] = s->failCount;

    // 读取失败必须能自愈：线材弯折/接触抖动会让从机在中途拉住 SDA，
    // 之后每次读都失败。原来只累加 failCount、没有任何恢复动作，
    // 这颗 IMU 就永久失联到重启为止。
    if (s->failCount == 3) {
      // 第一次补救：补 9 个时钟把总线解开
      si2cUnlockBus(s->sda, s->scl);
    } else if (s->failCount == 10) {
      // 还不行就重新上电配置这颗（软复位 + 重新设量程/输出率）
      if (!imuInitSlot(slot)) {
        Serial.printf("IMU: slot%d reinit failed\n", slot);
      } else {
        Serial.printf("IMU: slot%d reinitialized after I2C failures\n", slot);
      }
    } else if (s->failCount >= 40) {
      // 连续失败太久，先给总线一个干净状态，下轮再试
      si2cUnlockBus(s->sda, s->scl);
      s->failCount = 10;
      g_imuFail[slot] = s->failCount;
    }

    return;
  }

  // 读成功就清零：只关心"连续"失败，偶发一次不该触发重置
  if (s->failCount > 0) {
    s->failCount = 0;
  }
  g_imuFail[slot] = 0;

  const int16_t gx = (int16_t)((raw[1] << 8) | raw[0]);
  const int16_t gy = (int16_t)((raw[3] << 8) | raw[2]);
  const int16_t gz = (int16_t)((raw[5] << 8) | raw[4]);
  const int16_t axRaw = (int16_t)((raw[7] << 8) | raw[6]);
  const int16_t ayRaw = (int16_t)((raw[9] << 8) | raw[8]);
  const int16_t azRaw = (int16_t)((raw[11] << 8) | raw[10]);

  // 每颗 IMU 各自的轴向映射：6 颗贴的位置/朝向都不同，共用一份映射必然错 5 颗。
  // 映射必须在单位换算和姿态融合之前做，否则积分出来的四元数还是错的。
  const int16_t accRaw[3] = { axRaw, ayRaw, azRaw };
  const int16_t gyroRaw[3] = { gx, gy, gz };
  int16_t mappedAcc[3] = { accRaw[0], accRaw[1], accRaw[2] };
  int16_t mappedGyro[3] = { gyroRaw[0], gyroRaw[1], gyroRaw[2] };
  for (int axis = 0; axis < 3; axis++) {
    const int src = (g_imuMap[slot][axis] >= 0 && g_imuMap[slot][axis] <= 2) ? g_imuMap[slot][axis] : axis;
    const int16_t sign = (g_imuMapSign[slot][axis] < 0) ? -1 : 1;
    mappedAcc[axis] = sign * accRaw[src];
    mappedGyro[axis] = sign * gyroRaw[src];
  }

  const int16_t ax = mappedAcc[0];
  const int16_t ay = mappedAcc[1];
  const int16_t az = mappedAcc[2];
  const int16_t gxM = mappedGyro[0];
  const int16_t gyM = mappedGyro[1];
  const int16_t gzM = mappedGyro[2];

  const uint32_t nowUs = micros();
  float dt = s->lastMicros == 0 ? (1.0f / 50.0f) : (float)(nowUs - s->lastMicros) * 1e-6f;
  s->lastMicros = nowUs;
  if (dt <= 0.0f || dt > 0.2f) {
    dt = 1.0f / 50.0f;
  }

  const float accScale = 1.0f / 16384.0f;
  const float gyroScale = (1.0f / 16.4f) * 0.017453292519943295f;

  const float axg = ax * accScale, ayg = ay * accScale, azg = az * accScale;
  const float gx_raw = gxM * gyroScale;
  const float gy_raw = gyM * gyroScale;
  const float gz_raw = gzM * gyroScale;

  const float gxr = gx_raw - s->gbias[0];
  const float gyr_ = gy_raw - s->gbias[1];
  const float gzr = gz_raw - s->gbias[2];

  // 运行时零偏重标。
  //
  // 旧实现的死锁：用「已经减掉 gbias 的 gxr」判断静止（gyroMag < 0.05 rad/s），
  // 但如果上电标定残留的零偏本身就 > 3°/s，gyroMag 永远超阈值 →
  // stillCount 一直被清零 → gbias 永远得不到更新 → yaw 一直漂（实测五指 1~3°/s）。
  //
  // 新实现：加速度计给重力参考（|a| 接近 1g），陀螺残差给「角速度本身接近零」的门控。
  // 只靠加速度不行：手指匀速转动时 |a| 仍然≈1g，会把真实运动学进零偏。
  // 同时给 gbias 幅值限幅，避免异常样本把零偏带飞。
  const float accMag = sqrtf((axg * axg) + (ayg * ayg) + (azg * azg));
  const bool accStable = accMag > 0.9f && accMag < 1.1f;
  const float gyroDevMag = sqrtf((gxr * gxr) + (gyr_ * gyr_) + (gzr * gzr));
  const bool gyroStill = gyroDevMag < 0.20f; // 约 11.5°/s，超过视为在动
  if (accStable && gyroStill) {
    if (s->stillCount < 2000) {
      s->stillCount++;
    }
  } else {
    s->stillCount = 0;
  }

  if (s->stillCount >= 100) {
    // k=0.01：约 100 帧（2 秒）吃掉 63% 的残余零偏，比原来 0.002 快 5 倍。
    // 注意这里用 gx_raw（未减零偏）当目标值 —— 这正是要消除的偏差本身。
    const float k = 0.01f;
    const float kMaxBias = 0.35f; // ±20°/s，超出说明不是零偏而是运动
    const float rawGyro[3] = { gx_raw, gy_raw, gz_raw };
    for (int axis = 0; axis < 3; axis++) {
      float bias = s->gbias[axis] + (rawGyro[axis] - s->gbias[axis]) * k;
      if (bias > kMaxBias) bias = kMaxBias;
      if (bias < -kMaxBias) bias = -kMaxBias;
      s->gbias[axis] = bias;
    }
  }

  s->gxOut = gxr;
  s->gyOut = gyr_;
  s->gzOut = gzr;
  s->axOut = axg;
  s->ayOut = ayg;
  s->azOut = azg;
  s->accMagOut = accMag;
  s->fresh = true;

  attitudeUpdate(s, axg, ayg, azg, gxr, gyr_, gzr, dt);
}

static void pollImuOnly() {
  const uint32_t now = millis();
  if ((int32_t)(now - g_qNextMs) < 0) {
    return;
  }
  g_qNextMs = now + (uint32_t)(1000 / (imuHz > 0 ? imuHz : 50));

  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
    g_imu[slot].fresh = false;
    imuUpdateSlot(slot);
  }

  // OFQ 格式（v10 起每颗 12 个字段）：
  //   OFQ,seq,ms,n, ch,qw,qx,qy,qz,gx,gy,gz,amag,ax,ay,az, ch,...
  // qw..qz 仅用于预览/兼容；gx/gy/gz 是映射后、减零偏的角速度（rad/s），
  // amag 是加速度幅值（g），ax/ay/az 是映射后的加速度向量（g）。
  // 采样失败（fresh=false）时角速度与加速度发 0，GUI 会重置该指积分状态。
  char packet[768];
  int len = snprintf(packet, sizeof(packet), "OFQ,%lu,%lu,%d",
                     (unsigned long)g_qSeq++, (unsigned long)now, g_imuCount);

  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS && len > 0 && len < (int)sizeof(packet) - 112; slot++) {
    if (!g_imu[slot].present) {
      continue;
    }
    if (g_imu[slot].fresh) {
      len += snprintf(packet + len, sizeof(packet) - len, ",%u,%.4f,%.4f,%.4f,%.4f,%.4f,%.4f,%.4f,%.4f,%.4f,%.4f,%.4f",
                      (unsigned)slot, g_imu[slot].qw, g_imu[slot].qx, g_imu[slot].qy, g_imu[slot].qz,
                      g_imu[slot].gxOut, g_imu[slot].gyOut, g_imu[slot].gzOut,
                      g_imu[slot].accMagOut,
                      g_imu[slot].axOut, g_imu[slot].ayOut, g_imu[slot].azOut);
    } else {
      len += snprintf(packet + len, sizeof(packet) - len, ",%u,%.4f,%.4f,%.4f,%.4f,0.0000,0.0000,0.0000,0.0000,0.0000,0.0000,0.0000",
                      (unsigned)slot, g_imu[slot].qw, g_imu[slot].qx, g_imu[slot].qy, g_imu[slot].qz);
    }
  }

  len += snprintf(packet + len, sizeof(packet) - len, "\n");

  if (len > 0 && WiFi.status() == WL_CONNECTED && udpTargetValid) {
    udp.beginPacket(hostIp, hostUdpPort);
    udp.write((const uint8_t*)packet, (size_t)len);
    udp.endPacket();
  }

  if (imuSerialDebug) {
    Serial.print(packet);
  }
}

static void imuCalibrateBias() {
  const int samples = 60;
  for (uint8_t slot = 0; slot < OPENFINGER_IMU_CHANNELS; slot++) {
    ImuAxisState* s = &g_imu[slot];
    if (!s->present) {
      continue;
    }

    double sum[3] = {0, 0, 0};
    int ok = 0;
    for (int i = 0; i < samples; i++) {
      uint8_t raw[6];
      if (si2cReadRegs(s->sda, s->scl, s->addr, 0x0C, raw, 6)) {
        const int16_t rawGyro[3] = {
          (int16_t)((raw[1] << 8) | raw[0]),
          (int16_t)((raw[3] << 8) | raw[2]),
          (int16_t)((raw[5] << 8) | raw[4]),
        };
        // 必须和 imuUpdateSlot() 一样先套每颗 IMU 的轴向映射：
        // 运行时是「映射后减 gbias」，这里不映射的话零偏会被减到错误的轴上。
        for (int axis = 0; axis < 3; axis++) {
          const int src = (g_imuMap[slot][axis] >= 0 && g_imuMap[slot][axis] <= 2) ? g_imuMap[slot][axis] : axis;
          const int16_t sign = (g_imuMapSign[slot][axis] < 0) ? -1 : 1;
          sum[axis] += (double)(sign * rawGyro[src]);
        }
        ok++;
      }
      delay(5);
    }

    if (ok > 10) {
      const float scale = (1.0f / 16.4f) * 0.017453292519943295f;
      s->gbias[0] = (float)(sum[0] / ok) * scale;
      s->gbias[1] = (float)(sum[1] / ok) * scale;
      s->gbias[2] = (float)(sum[2] / ok) * scale;
      Serial.printf("IMU: slot%d bias %.4f %.4f %.4f rad/s\n",
                    slot, s->gbias[0], s->gbias[1], s->gbias[2]);
    }
  }
}

// 给 OFIMUSCAN 用的：在指定引脚上用软 I2C 探 0x68/0x69
static void imuSoftScan(int sda, int scl, String* out) {
  pinMode(sda, INPUT_PULLUP);
  pinMode(scl, INPUT_PULLUP);
  delayMicroseconds(300);
  const int idleSda = digitalRead(sda);
  const int idleScl = digitalRead(scl);
  if (idleSda == 0) {
    si2cUnlockBus(sda, scl);
  }

  *out += " idle(sda=" + String(idleSda) + ",scl=" + String(idleScl) + ") ack=[";
  bool first = true;
  const uint8_t addrs[2] = {0x68, 0x69};
  for (int k = 0; k < 2; k++) {
    uint8_t id = 0;
    const bool ok = si2cReadRegs(sda, scl, addrs[k], 0x00, &id, 1);
    if (!first) {
      *out += ",";
    }
    first = false;
    *out += "0x" + String(addrs[k], HEX) + (ok ? ("(id=0x" + String(id, HEX) + ")") : String("(no)"));
  }
  *out += "]";
}

#endif  // OPENFINGER_IMU_ONLY

void setup() {
  Serial.begin(115200);
  delay(500);

  deviceName = makeDeviceName();

  ledInit();

  loadRuntimeConfig();

#if !OPENFINGER_IMU_ONLY
  batteryInit();
  trackingSwitchInit();
  joystickSwitchInit();
  buttonInit();
  trackingEnabledCached = readTrackingEnabled();

  analogReadResolution(12);
  analogSetAttenuation(ADC_11db);

  batteryInit();
  trackingSwitchInit();
  joystickSwitchInit();
  buttonInit();
  trackingEnabledCached = readTrackingEnabled();

  imuApplyConfig();
#else
  imuOnlyInit();
  // 上电做一次陀螺零偏标定：gbias 默认是 {0,0,0}，不标定的话每颗 IMU 的
  // 零偏会直接进积分，表现为"手掌不动，姿态也在缓慢漂移"。
  // 要求上电时保持静止；静止检测也会在运行时继续微调。
  imuCalibrateBias();
#endif

  WiFi.mode(WIFI_STA);
  WiFi.setSleep(false);
  // 重连由 handleWifiLink() 自己驱动（带退避），不用 ESP-IDF 的自动重连。
  WiFi.setAutoReconnect(false);

  udp.begin(OPENFINGER_UDP_CONTROL_PORT);   // 固定端口，接收 GUI 配置命令
  lastHostUdpMs = millis();
  Serial.println();
  Serial.printf("OpenFinger %s USB Serial ADC %luFPS %s\n", OPENFINGER_BOARD_TARGET, (unsigned long)adcFps, OPENFINGER_FIRMWARE_VERSION);
  printSerialStatus();

  trySavedWifi();
}

// 接收 GUI 通过 UDP 下发的配置命令（与串口命令共用同一套解析）。
static void pollUdpControl() {
  int packetSize = udp.parsePacket();
  if (packetSize <= 0) {
    return;
  }

  lastHostUdpMs = millis();

  char buf[512];
  int len = udp.read(buf, sizeof(buf) - 1);
  if (len <= 0) {
    return;
  }
  buf[len] = 0;

  IPAddress remoteIp = udp.remoteIP();
  uint16_t remotePort = udp.remotePort();

  String line(buf);
  line.trim();
  if (line.length() == 0) {
    return;
  }

  // 只接受配置主机（host_ip）发来的命令。host_ip 还没配好时（首次配网阶段）
  // 放行，否则设备永远没法接受第一条命令。
  // 破坏性命令（OFRESET）无论如何都不接受 UDP 下发。
  const bool fromConfiguredHost = udpTargetValid && remoteIp == hostIp;
  if (udpTargetValid && !fromConfiguredHost) {
    udp.beginPacket(remoteIp, remotePort);
    udp.print("ERR source-not-allowed\n");
    udp.endPacket();
    return;
  }

  handleSerialLine(line, /*allowDestructive=*/false);

  udp.beginPacket(remoteIp, remotePort);
  udp.print("OK ");
  udp.println(statusJson());
  udp.endPacket();
}

void loop() {
  pollSerial();
  pollUdpControl();
  updateIdentifyBlink();

  handleWifiLink();

#if OPENFINGER_IMU_ONLY
  // 过热保护：传感器绝对精度差，所以主要看"比开机基线高多少"。
  // 但必须再加一条绝对上限：如果开机时芯片已经是热的（例如刚刷完固件、
  // 或之前一直在流数据），基线本身就很高，+50℃ 的门槛永远够不到，
  // 保护等于失效（实测开机基线 105℃ 时 hotLimit 变成 155℃，永不触发）。
  static uint32_t lastTempCheckMs = 0;
  static bool overheated = false;
  static int baselineTempC = INT_MIN;
  if (millis() - lastTempCheckMs > 2000) {
    lastTempCheckMs = millis();
    const int chipTemp = readChipTempC();
    if (chipTemp > 0) {
      if (baselineTempC == INT_MIN) {
        baselineTempC = chipTemp;
      }

      // 相对基线 +40℃ 或绝对 90℃，两者任一满足就降载
      const int hotLimit = min(baselineTempC + 40, 90);
      // 回落到 80℃ 以下、且低于基线 +30℃ 再恢复（留 10℃ 迟滞）
      const int coolLimit = min(baselineTempC + 30, 80);
      if (!overheated && chipTemp >= hotLimit) {
        overheated = true;
        Serial.printf("THERMAL: %d C (baseline %d C), IMU polling paused\n", chipTemp, baselineTempC);
      } else if (overheated && chipTemp <= coolLimit) {
        overheated = false;
        Serial.printf("THERMAL: %d C (baseline %d C), IMU polling resumed\n", chipTemp, baselineTempC);
      }
    }
  }

  if (!overheated) {
    pollImuOnly();
  }
  if (WiFi.status() == WL_CONNECTED) {
    if (!identifyActive) ledSet(true);
    sendHeartbeat();
  } else if (!identifyActive) {
    ledSet(false);
  }
#else
  // readTrackingEnabled() 内部就会更新 trackingEnabledCached，
  // 旧写法 "拿返回值和缓存比较" 永远相等，整段是死代码。改成前后对比。
  const bool trackingBefore = trackingEnabledCached;
  readTrackingEnabled();
  if (trackingEnabledCached != trackingBefore) {
    printSerialStatus();
  }

  pollImu();

  if (WiFi.status() == WL_CONNECTED) {
    if (!identifyActive) ledSet(true);
    sendHeartbeat();
  } else if (!identifyActive) {
    ledSet(false);
  }

  // 没连 Wi-Fi 时也发帧（走串口）：校准页/设置页要靠它显示手指数据
  sendAdcFrame();
#endif

  delay(2);
}

// 按键（A/B/系统键）或摇杆按下时，把震动反馈引脚拉高；松开拉低。
#if !OPENFINGER_IMU_ONLY
static void driveHapticIfNeeded() {
  if (hapticPin < 0) {
    return;
  }

  static bool lastPressed = false;
  static uint32_t stopAtMs = 0;

  bool pressed = readButtonFlags() != 0;
  if (!pressed && joystickSwPin >= 0) {
    pressed = readJoystickSwitchFlag() == 1;
  }

  const uint32_t now = millis();

  // 只在"按下的那一瞬间"触发一次短震，按住不放不会一直振
  if (pressed && !lastPressed) {
    stopAtMs = now + (uint32_t)hapticPulseMs;
  }

  // GUI 调完强度时的试震：立刻按当前时长震一次
  if (hapticTestRequested) {
    hapticTestRequested = false;
    stopAtMs = now + (uint32_t)hapticPulseMs;
  }
  lastPressed = pressed;

  const bool buzzing = stopAtMs != 0 && static_cast<int32_t>(stopAtMs - now) > 0;
  analogWrite(hapticPin, buzzing ? constrain(hapticDuty, 0, 255) : 0);
}
#endif  // !OPENFINGER_IMU_ONLY
