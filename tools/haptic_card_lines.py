"""Patch the haptic card by line numbers (safe against duplicates in other cards)."""
from pathlib import Path

X = Path(__file__).resolve().parent.parent / "src" / "OpenFinger.Control" / "Pages" / "CalibrationPage.xaml"
lines = X.read_text(encoding="utf-8").splitlines(keepends=True)

# 定位震动卡片范围
start = next(i for i, l in enumerate(lines) if "手套震动反馈设置" in l)
end = next(k for k in range(start, len(lines)) if lines[k].strip() == "</Border>")
print(f"震动卡片范围: {start+1}-{end+1}")


def replace_in_card(old: str, new: str, label: str, count_expected: int = 1) -> None:
    global lines
    hits = 0
    for i in range(start, end + 1):
        if old in lines[i]:
            lines[i] = lines[i].replace(old, new)
            hits += 1
    if hits != count_expected:
        raise SystemExit(f"[{label}] hits={hits} expected={count_expected}")
    print(f"patched: {label} ({hits} 处)")


replace_in_card('Text="中等"', 'Text="中（200）"', "强度初始文字")
replace_in_card('Text="低防抖"', 'Text="中（200ms）"', "时长初始文字")
replace_in_card('Value="1"', 'Value="2"', "时长初始值")
replace_in_card('ValueChanged="OnTuningSliderChanged"', 'ValueChanged="OnHapticSliderChanged"', "事件", 2)
replace_in_card('调节手指动作的整体跟随速率。推荐高精度或普通状态。',
                '按下按键或摇杆时马达的震动强弱：低 / 中 / 高。', "强度说明")
replace_in_card('预防手腕微颤造成的手指虚幻抽搐。越强越稳定，但会有细微惯性。',
                '每次震动持续的时间：短 / 中 / 长。只在按下瞬间触发一次。', "时长说明")

X.write_text("".join(lines), encoding="utf-8")
print("done")
