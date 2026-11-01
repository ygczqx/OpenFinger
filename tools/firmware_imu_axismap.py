from pathlib import Path

p = Path(__file__).resolve().parent.parent / "src" / "firmware" / "esp32c3" / "esp32c3-openfinger.ino"
t = p.read_text(encoding="utf-8")


def rep(old, new, label):
    global t
    if t.count(old) != 1:
        raise SystemExit(f"[{label}] count={t.count(old)}")
    t = t.replace(old, new, 1)
    print("patched:", label)


# 1) 轴向映射变量
rep("static void imuApplyConfig();",
'''static void imuApplyConfig();

// 轴向映射：传感器实际安装方向与"X右/Y前/Z上"不一致时用来纠正
// imuMap[i] = 第 i 个输出轴取自哪个原始轴(0=X,1=Y,2=Z)；imuMapSign[i] 为符号
int imuMap[3] = {0, 1, 2};
int imuMapSign[3] = {1, 1, 1};''',
    "映射变量")

# 2) 解析 imu_map（形如 "x,-z,y"）
rep('  String imuSerialText = getParam(query, "imu_serial");',
'''  String imuSerialText = getParam(query, "imu_serial");
  String imuMapText = getParam(query, "imu_map");''',
    "解析 imu_map 参数")

rep('  if (imuSerialText.length() > 0) { imuSerialDebug = imuSerialText.toInt() != 0; }',
'''  if (imuSerialText.length() > 0) { imuSerialDebug = imuSerialText.toInt() != 0; }

  if (imuMapText.length() > 0) {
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
    "应用 imu_map")

# 3) 上报前应用映射
rep('''  const long axMg = (long)ax * 1000L / 16384L;
  const long ayMg = (long)ay * 1000L / 16384L;
  const long azMg = (long)az * 1000L / 16384L;
  const long gxMdps = (long)gx * 10000L / 164L;
  const long gyMdps = (long)gy * 10000L / 164L;
  const long gzMdps = (long)gz * 10000L / 164L;''',
'''  const long rawAcc[3] = { ax, ay, az };
  const long rawGyr[3] = { gx, gy, gz };

  long axMg = 0, ayMg = 0, azMg = 0, gxMdps = 0, gyMdps = 0, gzMdps = 0;
  long* outAcc[3] = { &axMg, &ayMg, &azMg };
  long* outGyr[3] = { &gxMdps, &gyMdps, &gzMdps };

  for (int i = 0; i < 3; i++) {
    const int src = (imuMap[i] >= 0 && imuMap[i] <= 2) ? imuMap[i] : i;
    const long sign = (imuMapSign[i] < 0) ? -1 : 1;
    *outAcc[i] = sign * rawAcc[src] * 1000L / 16384L;
    *outGyr[i] = sign * rawGyr[src] * 10000L / 164L;
  }''',
    "应用映射到输出")

# 4) 状态里回显映射
rep('  json += ",\\"imu_hz\\":" + String(imuHz);',
'''  json += ",\\"imu_hz\\":" + String(imuHz);
  json += ",\\"imu_map\\":\\"" + String(imuMapSign[0] < 0 ? "-" : "") + String((char)('x' + imuMap[0])) +
          "," + String(imuMapSign[1] < 0 ? "-" : "") + String((char)('x' + imuMap[1])) +
          "," + String(imuMapSign[2] < 0 ? "-" : "") + String((char)('x' + imuMap[2])) + "\\"";''',
    "状态回显 imu_map")

p.write_text(t, encoding="utf-8")
print("done")
