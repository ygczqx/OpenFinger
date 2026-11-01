from pathlib import Path
p = Path("src/OpenFinger.Control/Core/FirmwareRuntimeTools.cs")
t = p.read_text(encoding="utf-8")

# 撤掉两处依赖未定义符号的代码，保证能编译
t = t.replace('            ["button_b_pin"] = buttonBPin.ToString(),\n            ["haptic_pin"] = hapticPin.ToString()\n',
              '            ["button_b_pin"] = buttonBPin.ToString()\n', 1)
t = t.replace('            HapticPin = GetInt(root, "haptic_pin", -1),\n', "", 1)
p.write_text(t, encoding="utf-8")
print("reverted: 命令构造/DTO 中未定义的 haptic 引用")
