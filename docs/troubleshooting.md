# 排查

这份文档只写常见故障。更细的内部状态看 GUI 的状态页和日志。

## 设备连不上

检查：

```text
USB 线是否支持数据
设备是否出现在串口列表
固件是否能响应 OFSTATUS
GUI 里左右手角色是否正确
Wi-Fi 配置是否写入
```

如果串口能看到设备，但 UDP 没数据，通常是 Wi-Fi、主机 IP 或端口配置问题。

## 设备 Wi-Fi 掉线后自己连不回来

0.3.0 之前的固件没有重连状态机：连接超时后只 `WiFi.disconnect()` 一次，状态永久停在
`error`；链路后来被 ESP-IDF 自己恢复，固件这边却不知道，`adc_streaming` 一直是 false。
只有重启设备才会重新走一遍 `trySavedWifi()` —— 这就是「改完配置必须拔电重启」的来源。

现在固件自己维护链路状态并做退避重试（2/4/8/16/30 s 封顶），掉线后会自动回到
`connected_streaming`，不需要再拔电。仍然连不上时按顺序查：

```text
2.4 GHz 频段（ESP32-S3 不支持 5 GHz，SSID 带 -5G 的连不上）
设备保存的 SSID 是否还存在于路由器
串口 OFSTATUS 里的 state / message
```

## 只能识别一只手

允许只连接一只手。先确认这不是正常半工作状态。

需要检查：

- 两块板子的 `role` 是否重复
- 两块板子的 IP 是否都在同一网络
- Service 是否收到两个不同 MAC 的 `OFADC`
- GUI 是否把旧设备缓存当成当前设备

角色重复时，后到的数据可能覆盖前一个状态。

## SteamVR 没有手

按这个顺序查：

```text
Service 是否运行
Driver 是否安装
SteamVR 是否加载 openfinger driver
OpenFinger.Control 是否正在运行，并向 127.0.0.1:39003 输出 OFRUNTIME
ControllerBridge 是否运行
```

Driver 问题不要先改固件。固件只负责输入，SteamVR 里有没有设备由 driver 决定。

## SteamVR Home 里手指能弯，VRChat 里不能

这不是骨架数据的问题，是**绑定**的问题。

SteamVR Home 直接渲染 driver 提交的骨架组件，不经过 SteamVR Input，所以只要
`UpdateSkeletonComponent` 在跑，Home 里手指就会弯。

VRChat 走的是 SteamVR Input 动作：它只使用**绑定到 `SkeletonLeftHand` /
`SkeletonRightHand` 动作**的骨架数据。这些绑定按控制器类型分发，VRChat 自带：

```text
bindings_knuckles.json
bindings_oculus_touch.json          bindings_vive_controller.json
bindings_holographic_controller.json
bindings_vd_hand_controller.json    ...
```

里面才有：

```text
/user/hand/left/input/skeleton/left   -> /actions/global/in/skeletonlefthand
```

`pico_controller`、`vive_tracker` 这类类型没有对应绑定文件，所以 VRChat 拿不到骨架，
avatar 手指不动；但 Home 仍然照常渲染。

处理：

```text
GUI -> SteamVR 页 -> 控制器预设 -> Valve Index / Knuckles
重启 SteamVR（控制器类型是设备创建时写进属性的，不能热改）
```

`Meta Quest 3`（`oculus_touch`）和 `HTC Vive Wand`（`vive_controller`）也有骨架绑定，
可以用；PICO / Vive Tracker 预设会牺牲 VRChat 的手指动画。

如果切到 Knuckles 后 VRChat 里仍然不动，再查两件事：

- `PICO Connect` 等串流驱动也在提交手部关节（`update hand joints`），可能在抢左右手角色；
- VRChat 自身的绑定制被改过（SteamVR 绑定界面里给 VRChat 手动换过控制器）。

## 按钮或摇杆没反应

这通常是 ControllerBridge 问题，不是手套问题。

检查：

- SteamVR 是否能看到真实控制器
- Bridge 是否启动
- Bridge manifest 是否注册
- Driver 是否收到 controller UDP

OpenFinger 的固件不提供真实控制器按钮。

## 手指数据很抖

常见原因：

- 传感器固定不牢
- 线材拉扯
- ADC 范围太窄
- Wi-Fi 丢包
- 滤波参数太轻

先看原始 ADC。原始数据抖，后面只能缓解，不能根治。

## 固件刷写后版本不对

可能是刷错板子、刷错端口，或固件包 manifest 和 `.bin` 不一致。

处理：

```powershell
python x.py version
python x.py firmware --board esp32c3 --flash --port COM5
```

刷完重新读 `OFSTATUS`，不要只看 GUI 里的包名。

## 深色主题颜色异常

如果某个页面还是浅色，通常是 XAML 里还有硬编码颜色。

应该改成主题资源，不要在页面里直接写：

```xml
Background="#FFFFFF"
Foreground="#111827"
```

优先使用项目已有的 `Brush*` 资源。
