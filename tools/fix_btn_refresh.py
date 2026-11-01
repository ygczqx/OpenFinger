from pathlib import Path
p = Path("src/OpenFinger.Control/MainWindow.Backend.cs")
t = p.read_text(encoding="utf-8")

# 1) remove from the event-driven refresh
old = """        // 校准页的物理按键实时指示（直接反映设备上报）。
        CalibrationPageView.UpdateButtonStates(
            GetPhysicalButtonFlags("left"),
            GetPhysicalButtonFlags("right"));
"""
if t.count(old) != 1:
    raise SystemExit(f"remove-anchor count={t.count(old)}")
t = t.replace(old, "", 1)

# 2) add to the periodic runtime UI flush (runs on every packet tick)
anchor = "    private void FlushRuntimeUi()\n    {\n"
if t.count(anchor) != 1:
    raise SystemExit(f"flush-anchor count={t.count(anchor)}")
t = t.replace(
    anchor,
    anchor
    + "        // 按键卡片必须挂在周期性刷新上：RefreshUiFromState 是事件驱动的，按键不会触发它。\n"
    + "        CalibrationPageView.UpdateButtonStates(\n"
    + '            GetPhysicalButtonFlags("left"),\n'
    + '            GetPhysicalButtonFlags("right"));\n',
    1,
)
p.write_text(t, encoding="utf-8")
print("button card refresh moved to FlushRuntimeUi")
