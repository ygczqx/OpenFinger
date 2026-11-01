from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 1) 把解析逻辑抽成函数
rep('''  if (imuMapText.length() > 0) {
    // 形如 x,-z,y（逗号或空格分隔），每一项表示该输出轴取哪个原始轴
    int axis = 0;
    int i = 0;
    while (i < (int)imuMapText.length() && axis < 3) {
      int sign = 1;
      while (i < (int)imuMapText.length() && (imuMapText[i] == ' ' || imuMapText[i] == ',')) i++;
      if (i < (int)imuMapText.length() && (imuMapText[i] == '-' || imuMapText[i] == '+')) {
        if (imuMapText[i] == '-') sign = -1;
        i++;
      }
      if (i < (int)imuMapText.length()) {
        const char c = tolower(imuMapText[i]);
        int src = (c == 'x') ? 0 : (c == 'y') ? 1 : (c == 'z') ? 2 : -1;
        if (src >= 0) {
          imuMap[axis] = src;
          imuMapSign[axis] = sign;
          axis++;
        }
        i++;
      }
    }
  }''',
'''  if (imuMapText.length() > 0) {
    imuApplyMapText(imuMapText);
    prefs.putString("imu_map", imuMapText);
  }''',
    "改为调用函数 + 存 NVS")

# 2) 函数定义（放在 imuApplyConfig 前向声明之后）
rep("static bool imuReadRegsBytewise(uint8_t startReg, uint8_t* buffer, size_t length);",
'''static bool imuReadRegsBytewise(uint8_t startReg, uint8_t* buffer, size_t length);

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
}''',
    "映射函数")

# 3) 启动时加载
rep("  hapticPin = prefs.getInt(\"haptic_pin\", -1);",
'''  hapticPin = prefs.getInt("haptic_pin", -1);

  {
    String savedMap = prefs.getString("imu_map", "");
    if (savedMap.length() > 0) {
      imuApplyMapText(savedMap);
    }
  }''',
    "启动加载 imu_map")

p.write_text(t, encoding="utf-8")
print("done")
