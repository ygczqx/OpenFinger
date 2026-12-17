# Changelog

## 0.4.5

固件：

- POT 固件升到 0.3.6，IMU 固件升到 0.2.3（ESP32-S3 / ESP32-C3 各一套）。
- 修复：IMU 固件上报的 `report_hz` 取自 `adcFps`（电位器采样调度），
  导致界面显示的是设备里遗留的旧值（比如设 30Hz 却显示 90Hz）。
  现在纯 IMU 固件上报 `imuHz`，与实际数据频率一致。

固件刷写页：

- 固件包下拉只显示与当前目标板型一致的包（S3 / C3 分开）。
- 引脚配置卡片的「电池检测」改名为「其他功能」，并入追踪开关与震动反馈，一行 4 个选项。
- 删除了刷写设置下方的一整行按钮；「清空日志 / 验证设备 / 引脚配置写入 / 固件写入」
  移到引脚配置卡片底部，两个模式共用。
- 「恢复推荐」宽度对齐「读取配置」；IMU 模式下保留它的占位，
  保证「回报率 / 读取配置」在两种模式下位置一致。
- 修复：刷写或验证完成后，界面显示的固件版本会被设备对象里的旧值覆盖，
  出现「刚刷完显示 POT，几秒后变回 IMU」。现在优先使用最近一次验证确认的结果。
- 修复：「验证设备」没有先让出串口，USB 运行时读取器占用时验证必然失败。

## 0.4.1

- 修复：原始日志被「信号灯超时时间已到」刷屏。串口探测失败改为按异常类型和
  Win32 错误码（121 / 1460）判断是否记录，不再依赖会随系统语言本地化的消息文本；
  蓝牙串口这类必然超时的端口不再每轮询写一行日志。
- 修复：便携版/安装器包（驱动放在 `Driver/`）点「安装驱动」没有任何反应。
  根目录探测与驱动路径新增 `Driver/` 布局判定；`vrpathreg` 与 SteamVR 配置目录改为
  从注册表推导，不再回退到写死的 `A:\Steam`。
- 修复：旧驱动目录被删除后 `openvrpaths.vrpath` 里的残留注册无法识别，
  会让 SteamVR 启动时报驱动加载失败。现在按路径名（`...\openfinger` / `...\Driver`）
  识别这类残留，安装/卸载前自动清理，并同步刷新界面按钮状态。
- 首页快捷入口的「状态与日志」改为「状态」，与它实际打开的页面一致。

## 0.4.0

手势校准：

- 捏合采样从「固定 1.15 秒窗口 × 5」改为事件驱动：一次「明显偏离张开基线 → 回到基线」
  记一次，快慢由用户决定，不再按时间切片。
- 进入/退出阈值由张开阶段的采样噪声推出（`max(0.08, 3σ)` / `max(0.04, 1.5σ)`），
  不再写死数值；两指联合偏离取较小值，只动一根手指不算捏合。
- 每次只取平台段（偏离达到峰值 60% 的帧）做中位数，避免上升/下降斜坡把中位数拉低。
- 单次上限 3 秒（捏住不放时按平台段收尾并计入），整轮上限 20 秒；
  掉线期间不计时，已完成的次数不作废；峰值过小或平台不足 5 帧的一次作废重做。
- 校准对话框进度改为按捏合次数显示，实时提示当前阶段与相对基线的偏离量。

预览页：

- 改为直接加载 SteamVR 自带的 `vr_glove` 手套模型（slim 版），运行时从本地
  SteamVR 目录读取，不随安装包分发；缺失时退回占位模型。
- 姿态与驱动同源：复用 `HandSkeletonPose.h` 的张开/握拳表，CPU 蒙皮（每顶点 4 权重，
  权重按顶点归一化）。
- 手部朝向由网格自身的基向量算出（按关节统计顶点重心），左右手使用一致的手性，
  避免镜像导致的「一手手背、一手手心」。
- 支持实时手指弯曲驱动、拖拽旋转、滚轮缩放、骨架点云调试和 2x PNG 截图导出。
- 相机默认 yaw 180° / pitch 90° / 距离 1，拖动或缩放后写入
  `%LOCALAPPDATA%\OpenFinger\preview_camera.json`，下次启动沿用。

- 修复：手套切角色或断电后，SteamVR 仍显示旧的虚拟控制器「启用中」，甚至同时出现左右两个手套设备。
  在线判定改为只认每只手的实时数据（3 秒窗口），不再用上一包快照或配置角色推断。
- 驱动在没有运行时接收器时按「未连接」上报，不再回退成在线姿态。
- 修复：便携版/安装器包（驱动放在 `Driver/`）点「安装驱动」没有任何反应。
- 修复：旧驱动目录被删除后 `openvrpaths.vrpath` 里的残留注册无法识别，
  会让 SteamVR 启动时报驱动加载失败。现在按路径名（`...\openfinger` / `...\Driver`）
  识别这类残留，安装/卸载前自动清理，并同步刷新界面按钮状态。
  根目录探测与驱动路径新增 `Driver/` 布局判定；`vrpathreg` 与 SteamVR 配置目录改为
  从注册表推导，不再回退到写死的 `A:\Steam`。

## 0.3.3

IMU 手套（6 颗 BMI160）：

- 姿态融合从欧拉角互补滤波换成四元数 Mahony：不再有 gimbal lock；加速度计按 `|a|`
  偏离 1g 的程度自适应降权，快速屈指时不被线加速度带偏；采样用 `micros()` 计时。
- 陀螺零偏支持运行时重标：连续静止约 2 秒后缓慢更新，补偿温漂。
- 手指弯曲/张开改为「标定轴投影」：校准时记录张开→握拳、张开→五指的旋转轴，
  运行时取相对四元数绕该轴的投影角。安装角偏差不再计入弯曲量。
- 校准改为三次采样（伸直 / 握拳 / 五指张开），旧校准存档自动回退旧算法。
- 输出平滑自适应：静止 60 ms、快速变化 12 ms；curl/splay 加小死区。
- IMU 页面显示驱动实际收到的 curl/splay、静止标记和每根手指的校准角度。

状态页：


预览页：

- 骨架改为驱动当前的 Valve Index 参考骨架（31 骨），姿态表由
  `tools/gen_hand_pose_tables.py` 从 `HandSkeletonPose.h` 生成。

固件包：

- `esp32s3-supermini-pot-0.3.3`、`esp32s3-supermini-imu-0.1.3`。

## 0.3.2

固件包刷新与版本生成修复。

固件包：

- `esp32s3-supermini-0.3.1` 重命名为 `esp32s3-supermini-pot-0.3.2`，manifest id 改为
  `ofc-esp32s3-pot-0.3.2`，固件页可与 IMU 包区分。
- 两个 S3 固件包都用当前源码重建刷新：
  - POT 包补上 `chip_temp_c`（芯片温度）与 `host_active`（主机心跳）状态字段。
  - IMU 包版本推进到 `0.1.2-imu`。
- IMU manifest 的 `version` 改为 `0.1.2-imu`，与镜像里编译出的版本字符串一致。
- 移除不再维护的 `esp32c3-supermini-0.3.1` 固件包。

工具链：

- 修复 `python x.py version` 生成的 `src/firmware/common/openfinger_version.h`：
  `OPENFINGER_FIRMWARE_VERSION` 改为 `#ifndef` 保护，不再覆盖 platformio.ini 中按环境指定的
  固件版本（此前 IMU 构建会被改写成产品版本，IMU 包再次构建会报 `0.3.x` 而不是 `0.1.x-imu`）。
- 新增 `tools/check_firmware_packages.py`：校验固件包的镜像结构、XOR 校验和、追加 SHA-256、
  分区表、manifest 偏移、版本字符串以及 POT/IMU 变体指纹。

IMU：

- IMU 手套的手指弯曲改为「标定轴投影」：校准时记录张开→握拳的旋转轴，运行时取相对
  四元数绕该轴的有符号分量（twist），不再直接取欧拉 pitch。参考 SlimeVR 的 tracker
  安装标定思路，安装角偏差不再计入弯曲。旧校准存档自动回退旧算法。
- 校准保存新增 `AxisX/Y/Z` 字段；`docs/calibration.md` 补充说明。

ControllerBridge：

- 新增 `bindings_pico_controller.json` 并注册进 `actions.json`；`PrepareDeviceSpecificBindings()`
  之前是死代码（从未调用），现在会真正把绑定改写成具体设备路径，并在每次启动前归一化回
  `/user/hand/<side>`，避免换设备后绑定永久失效。
- 读取路径修正：action 数据必须 `bActive` 才算读到；始终先用 legacy `GetControllerState`
  建立基线，再覆盖真正 active 的 action 字段（之前只读 action，后台运行时每帧转发 0）。
- 设备匹配兜底：左右手不会选中同一台控制器；role / role hint / 序列号都判不出左右时
  （例如 Index 的 `LHR-xxxx` 序列号）使用唯一一台未匹配的控制器；已选中的手柄只在同一
  索引上串号一致时继续使用。
- 已知限制：PICO（vrlink）驱动不填充 legacy 控制器状态，后台进程也拿不到 action 数据，
  所以 PICO 上仍无法转发手柄输入；Valve Index / HTC Vive 走 legacy 路径可以工作。

GUI：

- 固件页移除「固件来源」卡片和「匹配建议」，只读取随程序发布的内置固件包；
  不再支持外部 manifest 和在线固件目录，减少一条容易配错的路径。
- 手势页改为**单一组合校准**：去掉「校准整只手」，每个组合在自己那一行的「实时状态」右侧
  有独立的校准按钮，只记录这一组的两根手指。
- 手势组合的手指可自选：每个槽位用两个下拉框选任意两根手指（例如「小指 + 无名指」），
  不再固定为拇指 + X。更换手指后旧校准自动失效并提示重新校准，原有校准数据保留。
- 降低手势映射延迟：触发判定改用未平滑分数（平滑只用于显示），
  去抖 70→35 ms、最小保持 90→50 ms、冷却 120→70 ms，运行时帧发布定时器
  从 Background 提升到 Normal 优先级。
- 校准和算法文档同步更新（`docs/gesture-algorithm.md`）。
- 清理绑定旧版本号的一次性脚本（`tools/` 下 6 个），并把 `docs/protocol.md` 的示例版本改为当前版本。

- 预览页骨架改为驱动当前使用的 Valve Index 参考骨架：姿态表由
  `tools/gen_hand_pose_tables.py` 从 `HandSkeletonPose.h` 生成，按五指弯曲度做位置插值 +
  四元数 slerp，与 SteamVR 里看到的骨架一致。

OpenFingerKit / 启动流程：

- 「启动 SteamVR」按钮改为只启动 SteamVR，不再顺带拉起 OpenFingerKit、也不再强制写
  `forward_controller_inputs`。OpenFingerKit 只能从状态页手动启停，或由设置页的
  「OpenFinger 启动时自动运行」开关在 GUI 启动时带起（默认关闭）。
- `forward_controller_inputs` 改为在「启动 OpenFingerKit」时打开，和 bridge 的生命周期绑定。

界面：

- 原「SteamVR」页并入「状态」页，左侧导航不再有单独的 SteamVR 入口
  （旧配置里的 `steamvr` 页面会自动落到状态页）。
- 驱动不再单独成卡：只保留一个按钮，已安装时显示「卸载驱动」、未安装时显示「安装驱动」，
  点击即执行对应操作。
- 状态页 SteamVR 卡片底色跟随状态：已安装+运行中=绿色，已安装+未运行=默认深灰，
  未安装+运行中=橙黄色，未安装+未运行=红色。
- OpenFingerKit 卡片文案更新：未启动时提示「启动后可将手柄输入桥接至手套内（暂不支持PICO手柄）」，
  已启动时显示「OpenFingerKit桥接组件已启动。」。
- 固件页把「电位器刷写」「IMU刷写」两个按钮合并为一个蓝色「开始刷写」：按当前选中的
  固件包决定流程——包名/ID 含 IMU 走 IMU 配置对话框，其余（POT 等）走通用准备刷写对话框。
- 两个刷写准备对话框的按钮统一为「取消 / 配置修改 / 继续刷写」；「配置修改」只把引脚定义
  下发到设备（POT 走运行配置命令、IMU 走 IMU 配置命令），不写固件，也不做刷后版本校验。
- 状态页同时接管控制器预设和高级模式下的运行摘要、原始日志。

## 0.3.1

固件健壮性与配置一致性修复。

固件：
- 芯片温度读取改为分段 + 校验：Arduino 的 `temperatureRead()` 固定用 -10~80℃ 档且忽略返回码，
  超过 80℃ 会给出 120℃ 这类无效值。现在先读 L2，接近上沿再切 L0（50~125℃）重读，
  检查 `esp_err_t`/NaN，超出 -20~125℃ 上报 -1。
- IMU 过热保护改为相对开机基线：比开机温度高 50℃ 停止 IMU 采样、回落到 +40℃ 恢复，
  不再依赖绝对 90/75℃ 阈值。


- 新增 Wi-Fi 链路状态机：连接超时/掉线不再停在 `error`，由固件按 2/4/8/16/30 s 退避重连，不需要再拔电重启。
- `adc_mask` 真正被解析；只下发 `role` 不再把它重置成 `31`。
- ADC 采样去掉每样本 150 µs 忙等，采样数 8 → 4，一帧从 ~7.6 ms 降到 ~1.5 ms；帧节拍改为累加，30 Hz 不再掉到 ~28 Hz。
- NeoPixel/LED 只在状态变化时写，不再每轮 loop 重写。
- 心跳 1 s → 1.5 s；`statusJson()` 加了 `reserve()`、去掉副作用（电池 2 s 采样一次，tracking 用缓存值）。
- `loop()` 里 tracking 变化判断改为前后对比（原来是永远相等的死代码）。
- UDP 控制通道只接受 `host_ip` 来源，`OFRESET` 仅允许 USB 串口。
- 修正 `#ifndef` 嵌套错误（按键默认值曾被嵌在电池满压的条件块里）。
- IMU 配置真正持久化：`imu_sda_list` / `imu_scl_list` / `imu_hz` / `imu_map` 原先在 `prefs` 未 `begin()`
  的情况下 `putString`，写入被静默丢弃（启动日志里是 `imu_sda_list NOT_FOUND`），导致配好 IMU 引脚后
  一重启就回到全 `-1`、IMU 页永远「等待数据」。现在统一在 `saveRuntimeConfig()` 里落盘。
- IMU 引脚冲突检查：SDA/SCL 与手指 ADC / 摇杆 / 马达 / 按键引脚重叠时直接拒绝配置并报错，
  不再写入一个必然不应答的配置。

GUI：

- 佩戴方式修改不再被 3 秒刷新覆盖：新增 12 s「待确认角色」窗口，改角色时作废串口/心跳缓存；设备回执、拒绝、无回执都会写进 `debug-role.log` 并在状态栏提示。
- 固件页引脚候选统一为 `GPIO1~13`（C3/S3 一致）。
- 文档：新增 VRChat 手指追踪绑定说明、Wi-Fi 掉线自恢复说明、UDP 控制通道约束。

## 0.1.0

Initial cleaned OpenFinger repository baseline.

- Removed deprecated `OpenFingerGUI` dependency and temporary Python prototype files.
- Added unified `VERSION` and `PROTOCOL_VERSION` files.
- Added generated version outputs for C#, C++/CMake, firmware, and SteamVR manifests.
- Rebuilt `x.py` as the single build, firmware, packaging, cleaning, and version-generation entry point.
- Added documentation for architecture, protocol, build flow, versioning, and cleanup decisions.
- Cleaned checked-in build/cache artifacts from the source tree.
