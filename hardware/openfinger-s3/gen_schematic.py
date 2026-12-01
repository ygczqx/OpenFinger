#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
OpenFinger S3 主板原理图生成器
=============================

一份数据 -> 三种产物:
  openfinger-s3.kicad_sch  KiCad 7 原理图 (可直接导入嘉立创EDA专业版)
  openfinger-s3.svg        预览图 (无需 EDA 即可查看)
  openfinger-s3-bom.csv    BOM

风格说明: 采用"网络标签式"画法 —— 每个引脚伸出 2.54mm 短线后接网络标签,
不画长距离连线。电气连接 100% 由标签保证, 几何上不会出现错接/漏接。

用法:  python gen_schematic.py
"""

import uuid
import math
import os
import csv
import html

HERE = os.path.dirname(os.path.abspath(__file__))
PROJECT = "openfinger-s3"

# --------------------------------------------------------------------------
# 基础工具
# --------------------------------------------------------------------------


def U():
    return str(uuid.uuid4())


def f(v):
    """KiCad 数字格式：去掉多余小数位"""
    v = round(float(v), 4)
    if abs(v - round(v)) < 1e-9:
        return str(int(round(v)))
    return ("%.4f" % v).rstrip("0").rstrip(".")


# --------------------------------------------------------------------------
# 符号库定义
#   gfx 图元: ('rect',x1,y1,x2,y2,fill) ('poly',[(x,y)..],width,fill)
#             ('circle',cx,cy,r,fill) ('arc',x1,y1,xm,ym,x2,y2) ('text',s,x,y,size)
#   pin  : (num, name, x, y, ang, length, etype)
#   角度: 0=引脚朝右(连接点在左) 180=朝左(连接点在右) 90=朝上(连接点在下) 270=朝下(连接点在上)
# --------------------------------------------------------------------------


class Sym:
    def __init__(self, name, prefix, pins, gfx, hide_numbers=False,
                 hide_names=False, power=False, name_offset=0.508):
        self.name = name
        self.prefix = prefix
        self.pins = pins
        self.gfx = gfx
        self.hide_numbers = hide_numbers
        self.hide_names = hide_names
        self.power = power
        self.name_offset = name_offset


P = lambda num, name, x, y, ang, ln=2.54, t="passive": (num, name, x, y, ang, ln, t)

SYMBOLS = {}


def reg(sym):
    SYMBOLS[sym.name] = sym
    return sym


# ---- 无源件 -------------------------------------------------------------
reg(Sym("R", "R",
        [P("1", "~", -3.81, 0, 0, 1.27), P("2", "~", 3.81, 0, 180, 1.27)],
        [("rect", -2.54, -1.016, 2.54, 1.016, False)],
        hide_numbers=True, hide_names=True))

reg(Sym("C", "C",
        [P("1", "~", -2.54, 0, 0, 1.778), P("2", "~", 2.54, 0, 180, 1.778)],
        [("poly", [(-0.762, -1.524), (-0.762, 1.524)], 0.3, False),
         ("poly", [(0.762, -1.524), (0.762, 1.524)], 0.3, False)],
        hide_numbers=True, hide_names=True))

reg(Sym("L", "L",
        [P("1", "~", -3.81, 0, 0, 1.27), P("2", "~", 3.81, 0, 180, 1.27)],
        [("arc", -2.54, 0, -1.905, 0.635, -1.27, 0),
         ("arc", -1.27, 0, -0.635, 0.635, 0, 0),
         ("arc", 0, 0, 0.635, 0.635, 1.27, 0),
         ("arc", 1.27, 0, 1.905, 0.635, 2.54, 0)],
        hide_numbers=True, hide_names=True))

_DTRI = [("poly", [(-2.54, 1.27), (-2.54, -1.27), (1.27, 0), (-2.54, 1.27)], 0.25, False),
         ("poly", [(1.27, 1.27), (1.27, -1.27)], 0.25, False)]

reg(Sym("D_SCHOTTKY", "D",
        [P("1", "A", -3.81, 0, 0, 1.27), P("2", "K", 3.81, 0, 180, 1.27)],
        _DTRI + [("poly", [(1.27, -1.27), (1.905, -1.27), (1.905, -0.635)], 0.25, False),
                 ("poly", [(1.27, 1.27), (0.635, 1.27), (0.635, 0.635)], 0.25, False)],
        hide_numbers=True, hide_names=True))

reg(Sym("LED", "D",
        [P("1", "A", -3.81, 0, 0, 1.27), P("2", "K", 3.81, 0, 180, 1.27)],
        _DTRI + [("poly", [(0.0, 1.9), (1.27, 2.9)], 0.25, False),
                 ("poly", [(1.27, 2.9), (0.75, 2.6)], 0.25, False),
                 ("poly", [(1.27, 2.9), (1.05, 2.3)], 0.25, False),
                 ("poly", [(1.27, 1.3), (2.54, 2.3)], 0.25, False),
                 ("poly", [(2.54, 2.3), (2.02, 2.0)], 0.25, False),
                 ("poly", [(2.54, 2.3), (2.32, 1.7)], 0.25, False)],
        hide_numbers=True, hide_names=True))

# ---- 开关 / 电位器 ------------------------------------------------------
reg(Sym("SW_PUSH", "SW",
        [P("1", "1", -6.35, 0, 0, 2.54), P("2", "2", 6.35, 0, 180, 2.54)],
        [("circle", -3.81, 0, 0.4, False), ("circle", 3.81, 0, 0.4, False),
         ("poly", [(-3.4, 0.9), (3.4, 0.9)], 0.25, False),
         ("poly", [(0, 0.9), (0, 2.54)], 0.25, False)],
        hide_numbers=True, hide_names=True))

reg(Sym("SW_SPDT", "SW",
        [P("1", "COM", -6.35, 0, 0, 2.54),
         P("2", "ON", 6.35, 2.54, 180, 2.54),
         P("3", "OFF", 6.35, -2.54, 180, 2.54)],
        [("circle", -3.81, 0, 0.4, False),
         ("circle", 3.81, 2.54, 0.4, False), ("circle", 3.81, -2.54, 0.4, False),
         ("poly", [(-3.4, 0.2), (3.4, 2.2)], 0.25, False)],
        hide_numbers=True, hide_names=True))

reg(Sym("POT", "RV",
        [P("1", "1", 0, 6.35, 270, 2.54), P("2", "2", 5.08, 0, 180, 2.54),
         P("3", "3", 0, -6.35, 90, 2.54)],
        [("rect", -2.54, -3.81, 2.54, 3.81, False),
         ("poly", [(-1.9, -1.2), (1.9, 1.2)], 0.3, False),
         ("poly", [(2.54, 0), (0.6, 0.0)], 0.3, False)],
        hide_numbers=True, hide_names=True))

# ---- 半导体 -------------------------------------------------------------
reg(Sym("Q_NMOS", "Q",
        [P("1", "G", -6.35, 0, 0, 3.81),
         P("2", "S", 2.54, -5.08, 90, 2.54),
         P("3", "D", 2.54, 5.08, 270, 2.54)],
        [("poly", [(-2.54, -2.54), (-2.54, 2.54)], 0.3, False),
         ("poly", [(-1.27, -2.54), (-1.27, -0.8)], 0.4, False),
         ("poly", [(-1.27, -0.6), (-1.27, 0.6)], 0.4, False),
         ("poly", [(-1.27, 0.8), (-1.27, 2.54)], 0.4, False),
         ("poly", [(-1.27, 1.7), (2.54, 1.7), (2.54, 2.54)], 0.25, False),
         ("poly", [(-1.27, -1.7), (2.54, -1.7), (2.54, -2.54)], 0.25, False),
         ("poly", [(-0.2, 0.0), (1.2, 0.0), (2.54, 1.7), (2.54, -1.7), (1.2, 0.0)], 0.25, False)],
        hide_numbers=True, hide_names=True))

# ---- 连接器 -------------------------------------------------------------
def conn_symbol(n, name=None, side_right=True):
    name = name or ("Conn_01x%02d" % n)
    step = 2.54
    top = (n - 1) * step / 2.0
    pins = []
    for i in range(n):
        y = top - i * step
        if side_right:
            pins.append(P(str(i + 1), "Pin_%d" % (i + 1), 6.35, y, 180, 2.54))
        else:
            pins.append(P(str(i + 1), "Pin_%d" % (i + 1), -6.35, y, 0, 2.54))
    h = top + 2.54
    gfx = [("rect", -3.81, -h, 3.81, h, False)]
    for i in range(n):
        y = top - i * step
        gfx.append(("poly", [(-3.81, y), (-2.2, y)], 0.25, False))
    return Sym(name, "J", pins, gfx, hide_numbers=False, hide_names=True)


reg(conn_symbol(2, "CONN_2"))
reg(conn_symbol(3, "CONN_3"))
reg(conn_symbol(5, "CONN_5"))

reg(Sym("JOY", "J",
        [P("1", "VCC", 6.35, 5.08, 180), P("2", "GND", 6.35, 2.54, 180),
         P("3", "VRX", 6.35, 0, 180), P("4", "VRY", 6.35, -2.54, 180),
         P("5", "SW", 6.35, -5.08, 180)],
        [("rect", -3.81, -7.62, 3.81, 7.62, False),
         ("circle", 0, 0, 2.2, False),
         ("circle", 0, 0, 0.9, False)],
        hide_numbers=False, hide_names=True))

reg(Sym("USB_C", "J",
        [P("1", "VBUS", 10.16, 7.62, 180), P("2", "GND", 10.16, 5.08, 180),
         P("3", "CC1", 10.16, 2.54, 180), P("4", "CC2", 10.16, 0, 180),
         P("5", "D+", 10.16, -2.54, 180), P("6", "D-", 10.16, -5.08, 180)],
        [("rect", -7.62, -10.16, 7.62, 10.16, False),
         ("rect", -5.08, -8.4, 5.08, -4.6, False)],
        hide_numbers=True, hide_names=True))

reg(Sym("MOTOR", "M",
        [P("1", "+", 6.35, 2.54, 180), P("2", "-", 6.35, -2.54, 180)],
        [("circle", 0, 0, 3.81, False),
         ("text", "M", 0, 0, 2.2)],
        hide_numbers=True, hide_names=True))

# ---- IC -----------------------------------------------------------------
reg(Sym("TP4056", "U",
        [P("1", "TEMP", -11.43, 5.08, 0), P("2", "PROG", -11.43, 2.54, 0),
         P("3", "GND", -11.43, 0, 0), P("4", "VCC", -11.43, -2.54, 0),
         P("8", "CE", 11.43, 5.08, 180), P("7", "CHRG", 11.43, 2.54, 180),
         P("6", "STDBY", 11.43, 0, 180), P("5", "BAT", 11.43, -2.54, 180)],
        [("rect", -8.89, -7.62, 8.89, 7.62, True)],
        hide_numbers=False, hide_names=False))

reg(Sym("MT3608", "U",
        [P("5", "IN", -10.16, 3.81, 0), P("4", "EN", -10.16, 1.27, 0),
         P("3", "FB", -10.16, -1.27, 0),
         P("1", "SW", 10.16, 3.81, 180), P("2", "GND", 10.16, 1.27, 180),
         P("6", "NC", 10.16, -1.27, 180)],
        [("rect", -7.62, -6.35, 7.62, 6.35, True)],
        hide_numbers=False, hide_names=False))

_mcu_left = ["5V", "GND", "3V3", "GPIO1", "GPIO2", "GPIO3", "GPIO4", "GPIO5", "GPIO6"]
_mcu_right = ["GPIO43", "GPIO44", "GPIO7", "GPIO8", "GPIO9", "GPIO10", "GPIO11", "GPIO12", "GPIO13"]
_mcu_pins = []
for _i, _nm in enumerate(_mcu_left):
    _y = 10.16 - _i * 2.54
    _mcu_pins.append(P(str(_i + 1), _nm, -12.7, _y, 0, 2.54))
for _i, _nm in enumerate(_mcu_right):
    _y = 10.16 - _i * 2.54
    _mcu_pins.append(P(str(_i + 10), _nm, 12.7, _y, 180, 2.54))

reg(Sym("ESP32S3_SUPERMINI", "U",
        _mcu_pins,
        [("rect", -10.16, -13.97, 10.16, 13.97, True)],
        hide_numbers=False, hide_names=False))

# --------------------------------------------------------------------------
# 原理图数据结构
# --------------------------------------------------------------------------


class Sch:
    def __init__(self):
        self.root = U()
        self.symbols = []      # 元件实例
        self.wires = []
        self.labels = []
        self.junctions = []
        self.noconns = []
        self.texts = []
        self.bom = []          # (ref, value, footprint, note)
        self.net_pins = {}     # net -> [(ref,pin)]


S = Sch()
STUB = 2.54


def sym_bbox(sym):
    """符号在符号坐标系下的包围盒 (minx, miny, maxx, maxy)，含引脚端点"""
    xs, ys = [], []
    for g in sym.gfx:
        if g[0] == "rect":
            xs += [g[1], g[3]]
            ys += [g[2], g[4]]
        elif g[0] == "poly":
            xs += [p[0] for p in g[1]]
            ys += [p[1] for p in g[1]]
        elif g[0] == "circle":
            xs += [g[1] - g[3], g[1] + g[3]]
            ys += [g[2] - g[3], g[2] + g[3]]
    for (_n, _nm, px, py, ang, ln, _t) in sym.pins:
        ex = px + ln * math.cos(math.radians(ang))
        ey = py + ln * math.sin(math.radians(ang))
        xs += [px, ex]
        ys += [py, ey]
    return min(xs), min(ys), max(xs), max(ys)


def place(sym_name, ref, value, x, y, nets, footprint="", dnp=False,
          note="", hide_value=False, prop_at=None, val_above=False, prop_dx=None):
    """放置一个元件；nets = {pin_number: net_name or None}"""
    sym = SYMBOLS[sym_name]
    x, y = round(x, 2), round(y, 2)
    bb = sym_bbox(sym)
    ref_y = y - bb[3] - 1.6
    val_y = (ref_y - 2.4) if val_above else (y - bb[1] + 1.6)
    ref_x, val_x = x, x
    if prop_dx is not None:          # 位号/值并排放在符号左侧
        ref_x, val_x = x + prop_dx, x + prop_dx
        ref_y, val_y = y - 1.8, y + 1.8
    inst = {"sym": sym, "ref": ref, "value": value, "x": x, "y": y,
            "footprint": footprint, "dnp": dnp, "uuid": U(),
            "hide_value": hide_value, "pins": [], "prop_at": prop_at,
            "ref_y": ref_y, "val_y": val_y, "ref_x": ref_x, "val_x": val_x}
    for (num, name, px, py, ang, ln, et) in sym.pins:
        inst["pins"].append({"num": num, "name": name, "px": px, "py": py,
                             "ang": ang, "len": ln, "uuid": U()})
    S.symbols.append(inst)
    S.bom.append((ref, value, footprint, note, dnp))

    for pin in inst["pins"]:
        net = nets.get(pin["num"], "__skip__")
        if net == "__skip__":
            continue
        cx, cy = x + pin["px"], y - pin["py"]
        if net is None:
            S.noconns.append((cx, cy))
            continue
        # 引出方向: 引脚角度的反方向
        ax = math.cos(math.radians(pin["ang"] + 180))
        ay = -math.sin(math.radians(pin["ang"] + 180))  # 图纸 Y 向下
        ex, ey = cx + ax * STUB, cy + ay * STUB
        S.wires.append(((cx, cy), (ex, ey)))
        ang = 0
        just = "left"
        if abs(ax) > 0.5:
            just = "left" if ax > 0 else "right"
        else:
            ang = 90
            just = "left" if ay < 0 else "right"
        S.labels.append({"net": net, "x": ex, "y": ey, "ang": ang, "just": just})
        S.net_pins.setdefault(net, []).append((ref, pin["num"], pin["name"]))
    return inst


def text(s, x, y, size=1.4, bold=False):
    S.texts.append({"s": s, "x": x, "y": y, "size": size, "bold": bold})


# --------------------------------------------------------------------------
# 电路定义
# --------------------------------------------------------------------------
GND = "GND"
V3 = "3V3"
V5 = "+5V"
VBUS = "VBUS"
BAT = "BAT_P"
VBAT_SW = "VBAT_SW"
BST = "BST_OUT"
SWN = "SW_NODE"

text("OpenFinger 手套主板  ·  ESP32-S3 SuperMini", 15, 12, 3.2, True)
text("单页 A2  ·  Rev A  ·  网络标签式画法（每引脚短线+标签，电气连接由标签保证）", 15, 18.5, 1.6)

# ---------------- ① 充电 ----------------
text("① USB-C 充电 + 电池 + 电源开关", 15, 27, 2.2, True)

place("USB_C", "J1", "USB-C 6P", 38, 62, {
    "1": VBUS, "2": GND, "3": "CC1", "4": "CC2", "5": None, "6": None},
    footprint="Connector_USB:USB_C_Receptacle_6P", note="充电口，仅用 5V", val_above=True)

place("R", "R1", "5.1k", 70, 44, {"1": "CC1", "2": GND},
      footprint="R_0603", note="USB-C CC 下拉")
place("R", "R2", "5.1k", 70, 62, {"1": "CC2", "2": GND},
      footprint="R_0603", note="USB-C CC 下拉")

place("C", "C1", "10uF", 30, 88, {"1": VBUS, "2": GND},
      footprint="C_0603", note="VBUS 去耦")

place("TP4056", "U1", "TP4056", 128, 95, {
    "1": GND, "2": "PROG", "3": GND, "4": VBUS,
    "8": VBUS, "7": "CHRG_N", "6": "STDBY_N", "5": BAT},
    footprint="SOIC-8_3.9x4.9mm_P1.27mm", note="1A 线性锂电充电")

place("R", "R3", "3.3k", 105, 128, {"1": "PROG", "2": GND},
      footprint="R_0603", note="Ibat≈430mA")

place("LED", "D1", "RED", 150, 140, {"1": "CHRG_A", "2": "CHRG_N"},
      footprint="LED_0603", note="充电中")
place("R", "R4", "1k", 150, 122, {"1": VBUS, "2": "CHRG_A"},
      footprint="R_0603", note="")

place("LED", "D2", "GRN", 185, 140, {"1": "STDBY_A", "2": "STDBY_N"},
      footprint="LED_0603", note="充满")
place("R", "R5", "1k", 185, 122, {"1": VBUS, "2": "STDBY_A"},
      footprint="R_0603", note="")

place("C", "C2", "10uF", 100, 145, {"1": BAT, "2": GND},
      footprint="C_0603", note="BAT 去耦")

place("CONN_2", "J2", "BATTERY", 205, 128, {"1": BAT, "2": GND},
      footprint="JST_PH_2P", note="锂电池（须自带保护板）", val_above=True)

place("SW_SPDT", "SW1", "POWER", 205, 62, {
    "1": BAT, "2": VBAT_SW, "3": None},
    footprint="SW_Slide_SPDT", note="总电源开关")

# ---------------- ② 升压 ----------------
text("② 5V 升压 MT3608（电池 → 5V，供 SuperMini 的 5V 引脚）", 250, 27, 2.2, True)

place("L", "L1", "10uH", 265, 52, {"1": VBAT_SW, "2": SWN},
      footprint="L_6.3x6.3", note="功率电感 ≥1A")
place("C", "C3", "22uF", 258, 84, {"1": VBAT_SW, "2": GND},
      footprint="C_0805", note="输入电容")
place("MT3608", "U2", "MT3608", 300, 90, {
    "5": VBAT_SW, "4": VBAT_SW, "3": "FB",
    "1": SWN, "2": GND, "6": None},
    footprint="SOT-23-6", note="1.2MHz 升压")
place("D_SCHOTTKY", "D3", "SS34", 330, 52, {"1": SWN, "2": BST},
      footprint="SMA", note="升压整流")
place("C", "C4", "22uF", 345, 80, {"1": BST, "2": GND},
      footprint="C_0805", note="输出电容")
place("R", "R6", "75k", 292, 128, {"1": BST, "2": "FB"},
      footprint="R_0603", note="Vout≈5.1V")
place("R", "R7", "10k", 292, 146, {"1": "FB", "2": GND},
      footprint="R_0603", note="")
place("D_SCHOTTKY", "D4", "SS14", 372, 52, {"1": BST, "2": V5},
      footprint="SMA", note="与 USB VBUS 或路")
place("C", "C6", "10uF", 372, 82, {"1": V5, "2": GND},
      footprint="C_0603", note="5V 去耦")

# ---------------- ③ 主控 ----------------
text("③ 主控 ESP32-S3 SuperMini（2×9 排母插座）", 448, 27, 2.2, True)

place("ESP32S3_SUPERMINI", "U3", "ESP32-S3 SuperMini", 500, 140, {
    "1": V5, "2": GND, "3": V3,
    "4": "SENSE_T", "5": "SENSE_I", "6": "SENSE_M", "7": "SENSE_R", "8": "SENSE_P",
    "9": "JOY_X",
    "10": None, "11": None,
    "12": "JOY_Y", "13": "JOY_SW", "14": "BTN_A", "15": "BTN_B",
    "16": "MOT_PWM", "17": "VBAT_SENSE", "18": None},
    footprint="2x09_P2.54", note="模块，用排母")

place("C", "C16", "10uF", 425, 100, {"1": V3, "2": GND},
      footprint="C_0603", note="3V3 去耦")
place("C", "C17", "100nF", 425, 120, {"1": V3, "2": GND},
      footprint="C_0603", note="")

# ---------------- ④ 弯折电位器 ----------------
text("④ 5 路弯折电位器输入（3V3 → 电位器 → ADC，并联 100nF）", 15, 172, 2.2, True)

_pots = [("RV1", "C7", "SENSE_T", "拇指 T"), ("RV2", "C8", "SENSE_I", "食指 I"),
         ("RV3", "C9", "SENSE_M", "中指 M"), ("RV4", "C10", "SENSE_R", "无名 R"),
         ("RV5", "C11", "SENSE_P", "小指 P")]
for _i, (_j, _c, _net, _nm) in enumerate(_pots):
    _y = 205 + _i * 30
    place("POT", _j, "10k", 34, _y, {"1": V3, "2": _net, "3": GND},
          footprint="Potentiometer_3P", note=_nm, prop_dx=-11.5)
    text(_nm, 15, _y - 4.0, 1.5)
    place("C", _c, "100nF", 68, _y, {"1": _net, "2": GND},
          footprint="C_0603", note="ADC 滤波")

# ---------------- ⑤ 摇杆 ----------------
text("⑤ 摇杆（HW-504 类，5P）", 210, 172, 2.2, True)
place("JOY", "J8", "JOYSTICK", 232, 212, {
    "1": V3, "2": GND, "3": "JOY_X", "4": "JOY_Y", "5": "JOY_SW"},
    footprint="CONN_5P_2.54", note="模拟摇杆", val_above=True)
place("C", "C12", "100nF", 262, 240, {"1": "JOY_X", "2": GND},
      footprint="C_0603", note="")

# ---------------- ⑥ 按键 ----------------
text("⑥ 按键 ×2（内部上拉，按下接地）", 330, 172, 2.2, True)
place("SW_PUSH", "SW2", "BTN_A", 350, 205, {"1": "BTN_A", "2": GND},
      footprint="SW_SMD_3x4", note="A 键")
place("SW_PUSH", "SW3", "BTN_B", 350, 238, {"1": "BTN_B", "2": GND},
      footprint="SW_SMD_3x4", note="B 键")
place("C", "C13", "100nF", 380, 205, {"1": "BTN_A", "2": GND},
      footprint="C_0603", note="消抖")
place("C", "C14", "100nF", 380, 238, {"1": "BTN_B", "2": GND},
      footprint="C_0603", note="消抖")

# ---------------- ⑦ 马达 ----------------
text("⑦ 震动马达驱动（低边 NMOS + 续流二极管）", 420, 172, 2.2, True)
place("Q_NMOS", "Q1", "AO3400A", 445, 225, {"1": "MOT_G", "2": GND, "3": "MOT_D"},
      footprint="SOT-23", note="低边开关", prop_dx=9.5)
place("R", "R8", "100R", 425, 195, {"1": "MOT_PWM", "2": "MOT_G"},
      footprint="R_0603", note="栅极串阻")
place("R", "R9", "100k", 425, 248, {"1": "MOT_G", "2": GND},
      footprint="R_0603", note="栅极下拉")
place("D_SCHOTTKY", "D5", "SS14", 480, 195, {"1": "MOT_D", "2": V3},
      footprint="SMA", note="续流")
place("MOTOR", "M1", "COIN 3V", 480, 240, {"1": V3, "2": "MOT_D"},
      footprint="Solder_Pad_2P", note="或 2P 排针")
place("C", "C15", "100nF", 505, 240, {"1": V3, "2": GND},
      footprint="C_0603", note="")

# ---------------- ⑧ 电池检测 ----------------
text("⑧ 电池电压检测（可选，ADC2 与 WiFi 冲突，默认不贴）", 210, 300, 2.2, True)
place("R", "R10", "100k", 230, 320, {"1": VBAT_SW, "2": "VBAT_SENSE"},
      footprint="R_0603", note="分压上臂", dnp=True)
place("R", "R11", "100k", 230, 345, {"1": "VBAT_SENSE", "2": GND},
      footprint="R_0603", note="分压下臂", dnp=True)
place("C", "C18", "100nF", 268, 332, {"1": "VBAT_SENSE", "2": GND},
      footprint="C_0603", note="", dnp=True)

# 顶部电源轨说明
text("电源树:  USB-C 5V → TP4056 → BAT_P →(SW1)→ VBAT_SW → MT3608 → 5.1V → D4 → +5V → U3.1(5V) → 模块 LDO → 3V3", 15, 380, 1.7)
text("注意:  J2 必须使用「带保护板」的锂电芯（建议 3.7V/300~500mAh）；否则请自行补 DW01A+8205A 过放保护。", 15, 388, 1.7)
text("       GPIO3 是 ESP32-S3 的 JTAG 选择 strapping 脚，电位器停在中位时上电可能进 JTAG 模式，属正常现象。", 15, 396, 1.7)
text("       刷机时请把 SW1 拨到 OFF 或拔掉电池，避免 5V 与 USB VBUS 相互倒灌（D4 已做或路，双保险）。", 15, 404, 1.7)

# --------------------------------------------------------------------------
# 校验
# --------------------------------------------------------------------------


def validate():
    errs = []
    for net, pins in S.net_pins.items():
        if len(pins) < 2:
            errs.append("单点网络 %s: %s" % (net, pins))
    refs = [b[0] for b in S.bom]
    dup = set(r for r in refs if refs.count(r) > 1)
    if dup:
        errs.append("位号重复: %s" % dup)
    return errs


# --------------------------------------------------------------------------
# KiCad 输出
# --------------------------------------------------------------------------


def sym_lib_sexpr(sym):
    o = []
    a = o.append
    a('    (symbol "%s:%s"' % (PROJECT, sym.name))
    if sym.hide_numbers:
        a('      (pin_numbers hide)')
    a('      (pin_names (offset %s)%s)' % (f(sym.name_offset), " hide" if sym.hide_names else ""))
    a('      (in_bom yes)')
    a('      (on_board yes)')
    a('      (property "Reference" "%s" (at 0 2.54 0)' % sym.prefix)
    a('        (effects (font (size 1.27 1.27)))')
    a('      )')
    a('      (property "Value" "%s" (at 0 -2.54 0)' % sym.name)
    a('        (effects (font (size 1.27 1.27)))')
    a('      )')
    a('      (property "Footprint" "" (at 0 0 0)')
    a('        (effects (font (size 1.27 1.27)) hide)')
    a('      )')
    a('      (property "Datasheet" "~" (at 0 0 0)')
    a('        (effects (font (size 1.27 1.27)) hide)')
    a('      )')
    # 图形
    a('      (symbol "%s_0_1"' % sym.name)
    for g in sym.gfx:
        if g[0] == "rect":
            _, x1, y1, x2, y2, fill = g
            a('        (rectangle (start %s %s) (end %s %s)' % (f(x1), f(y1), f(x2), f(y2)))
            a('          (stroke (width 0.254) (type default))')
            a('          (fill (type %s))' % ("background" if fill else "none"))
            a('        )')
        elif g[0] == "poly":
            _, pts, w, fill = g
            a('        (polyline (pts %s)' % " ".join("(xy %s %s)" % (f(px), f(py)) for px, py in pts))
            a('          (stroke (width %s) (type default))' % f(w))
            a('          (fill (type %s))' % ("background" if fill else "none"))
            a('        )')
        elif g[0] == "circle":
            _, cx, cy, r, fill = g
            a('        (circle (center %s %s) (radius %s)' % (f(cx), f(cy), f(r)))
            a('          (stroke (width 0.254) (type default))')
            a('          (fill (type %s))' % ("background" if fill else "none"))
            a('        )')
        elif g[0] == "arc":
            _, x1, y1, xm, ym, x2, y2 = g
            a('        (arc (start %s %s) (mid %s %s) (end %s %s)' % (f(x1), f(y1), f(xm), f(ym), f(x2), f(y2)))
            a('          (stroke (width 0.254) (type default))')
            a('          (fill (type none))')
            a('        )')
        elif g[0] == "text":
            _, s, tx, ty, size = g
            a('        (text "%s" (at %s %s 0)' % (s, f(tx), f(ty)))
            a('          (effects (font (size %s %s)))' % (f(size), f(size)))
            a('        )')
    a('      )')
    # 引脚
    a('      (symbol "%s_1_1"' % sym.name)
    for (num, name, px, py, ang, ln, et) in sym.pins:
        a('        (pin %s line (at %s %s %s) (length %s)' % (et, f(px), f(py), f(ang), f(ln)))
        a('          (name "%s" (effects (font (size 1.27 1.27))))' % name)
        a('          (number "%s" (effects (font (size 1.27 1.27))))' % num)
        a('        )')
    a('      )')
    a('    )')
    return "\n".join(o)


def build_kicad():
    o = []
    a = o.append
    a('(kicad_sch (version 20230121) (generator eeschema)')
    a('')
    a('  (uuid "%s")' % S.root)
    a('')
    a('  (paper "A2")')
    a('')
    a('  (title_block')
    a('    (title "OpenFinger S3 Main Board")')
    a('    (date "2026-11-14")')
    a('    (rev "A")')
    a('    (company "OpenFinger")')
    a('    (comment 1 "ESP32-S3 SuperMini carrier: 5x bend pot, joystick, 2 buttons, haptic motor, LiPo charger")')
    a('  )')
    a('')
    a('  (lib_symbols')
    used = []
    for inst in S.symbols:
        if inst["sym"].name not in used:
            used.append(inst["sym"].name)
    a("\n".join(sym_lib_sexpr(SYMBOLS[n]) for n in used))
    a('  )')
    a('')

    for w in S.wires:
        a('  (wire (pts (xy %s %s) (xy %s %s))' % (f(w[0][0]), f(w[0][1]), f(w[1][0]), f(w[1][1])))
        a('    (stroke (width 0) (type default))')
        a('    (uuid "%s")' % U())
        a('  )')
    if S.wires:
        a('')

    for (x, y) in S.noconns:
        a('  (no_connect (at %s %s) (uuid "%s"))' % (f(x), f(y), U()))
    if S.noconns:
        a('')

    for lb in S.labels:
        a('  (label "%s" (at %s %s %s)' % (lb["net"], f(lb["x"]), f(lb["y"]), lb["ang"]))
        a('    (effects (font (size 1.27 1.27)) (justify %s bottom))' % lb["just"])
        a('    (uuid "%s")' % U())
        a('  )')
    if S.labels:
        a('')

    for t in S.texts:
        a('  (text "%s" (at %s %s 0)' % (t["s"], f(t["x"]), f(t["y"])))
        a('    (effects (font (size %s %s)) (justify left bottom))' % (f(t["size"]), f(t["size"])))
        a('    (uuid "%s")' % U())
        a('  )')
    if S.texts:
        a('')

    for inst in S.symbols:
        sym = inst["sym"]
        x, y = inst["x"], inst["y"]
        a('  (symbol (lib_id "%s:%s") (at %s %s 0) (unit 1)' % (PROJECT, sym.name, f(x), f(y)))
        a('    (in_bom yes) (on_board yes) (dnp %s)' % ("yes" if inst["dnp"] else "no"))
        a('    (uuid "%s")' % inst["uuid"])
        ry = inst["ref_y"] if not inst["prop_at"] else inst["prop_at"][1]
        vy = inst["val_y"] if not inst["prop_at"] else inst["prop_at"][1] + 2.6
        a('    (property "Reference" "%s" (at %s %s 0)' % (inst["ref"], f(inst["ref_x"]), f(ry)))
        a('      (effects (font (size 1.27 1.27)))')
        a('    )')
        a('    (property "Value" "%s" (at %s %s 0)' % (inst["value"], f(inst["val_x"]), f(vy)))
        a('      (effects (font (size 1.27 1.27))%s)' % (" hide" if inst["hide_value"] else ""))
        a('    )')
        a('    (property "Footprint" "%s" (at %s %s 0)' % (inst["footprint"], f(x), f(y)))
        a('      (effects (font (size 1.27 1.27)) hide)')
        a('    )')
        a('    (property "Datasheet" "~" (at %s %s 0)' % (f(x), f(y)))
        a('      (effects (font (size 1.27 1.27)) hide)')
        a('    )')
        for pin in inst["pins"]:
            a('    (pin "%s" (uuid "%s"))' % (pin["num"], pin["uuid"]))
        a('    (instances')
        a('      (project "%s"' % PROJECT)
        a('        (path "/%s"' % S.root)
        a('          (reference "%s") (unit 1)' % inst["ref"])
        a('        )')
        a('      )')
        a('    )')
        a('  )')
        a('')

    a('  (sheet_instances')
    a('    (path "/" (page "1"))')
    a('  )')
    a(')')
    return "\n".join(o) + "\n"


# --------------------------------------------------------------------------
# SVG 预览
# --------------------------------------------------------------------------
W, H = 594, 420


def arc_points(x1, y1, xm, ym, x2, y2, n=24):
    """三点圆弧采样"""
    ax, ay, bx, by, cx, cy = x1, y1, xm, ym, x2, y2
    d = 2 * (ax * (by - cy) + bx * (cy - ay) + cx * (ay - by))
    if abs(d) < 1e-9:
        return [(x1, y1), (x2, y2)]
    ux = ((ax * ax + ay * ay) * (by - cy) + (bx * bx + by * by) * (cy - ay) + (cx * cx + cy * cy) * (ay - by)) / d
    uy = ((ax * ax + ay * ay) * (cx - bx) + (bx * bx + by * by) * (ax - cx) + (cx * cx + cy * cy) * (bx - ax)) / d
    r = math.hypot(ax - ux, ay - uy)
    a1 = math.atan2(ay - uy, ax - ux)
    a2 = math.atan2(cy - uy, cx - ux)
    am = math.atan2(by - uy, bx - ux)
    # 选择经过中点的方向
    def norm(a):
        while a < 0:
            a += 2 * math.pi
        return a
    da = norm(a2 - a1)
    if not (norm(am - a1) <= da + 1e-6):
        da = da - 2 * math.pi
    return [(ux + r * math.cos(a1 + da * i / n), uy + r * math.sin(a1 + da * i / n)) for i in range(n + 1)]


def build_svg():
    o = []
    a = o.append
    a('<svg xmlns="http://www.w3.org/2000/svg" width="%d" height="%d" viewBox="0 0 %d %d">' % (W * 3, H * 3, W, H))
    a('<rect width="%d" height="%d" fill="#ffffff"/>' % (W, H))
    a('<g font-family="DejaVu Sans Mono, Consolas, monospace" fill="#111">')

    # 元件图形
    for inst in S.symbols:
        sym, x, y = inst["sym"], inst["x"], inst["y"]

        def mp(px, py):
            return (x + px, y - py)

        for g in sym.gfx:
            if g[0] == "rect":
                _, x1, y1, x2, y2, fill = g
                p1, p2 = mp(x1, y1), mp(x2, y2)
                a('<rect x="%.2f" y="%.2f" width="%.2f" height="%.2f" fill="%s" stroke="#1f2937" stroke-width="0.3"/>'
                  % (min(p1[0], p2[0]), min(p1[1], p2[1]), abs(p2[0] - p1[0]), abs(p2[1] - p1[1]),
                     "#eef2f7" if fill else "none"))
            elif g[0] == "poly":
                _, pts, w, fill = g
                pp = [mp(px, py) for px, py in pts]
                a('<polyline points="%s" fill="%s" stroke="#1f2937" stroke-width="%.2f"/>'
                  % (" ".join("%.2f,%.2f" % p for p in pp), "#eef2f7" if fill else "none", max(w, 0.25)))
            elif g[0] == "circle":
                _, cx, cy, r, fill = g
                c = mp(cx, cy)
                a('<circle cx="%.2f" cy="%.2f" r="%.2f" fill="%s" stroke="#1f2937" stroke-width="0.3"/>'
                  % (c[0], c[1], r, "#eef2f7" if fill else "none"))
            elif g[0] == "arc":
                pts = arc_points(*g[1:])
                pp = [mp(px, py) for px, py in pts]
                a('<polyline points="%s" fill="none" stroke="#1f2937" stroke-width="0.3"/>'
                  % " ".join("%.2f,%.2f" % p for p in pp))
            elif g[0] == "text":
                _, s, tx, ty, size = g
                c = mp(tx, ty)
                a('<text x="%.2f" y="%.2f" font-size="%.2f" text-anchor="middle" dominant-baseline="middle">%s</text>'
                  % (c[0], c[1], size, html.escape(s)))

        # 引脚
        for pin in inst["pins"]:
            cx, cy = mp(pin["px"], pin["py"])
            ang = math.radians(pin["ang"])
            bx, by = cx + pin["len"] * math.cos(ang), cy - pin["len"] * math.sin(ang)
            a('<line x1="%.2f" y1="%.2f" x2="%.2f" y2="%.2f" stroke="#1f2937" stroke-width="0.28"/>' % (cx, cy, bx, by))
            if not sym.hide_numbers:
                a('<text x="%.2f" y="%.2f" font-size="0.9" fill="#b91c1c" text-anchor="middle">%s</text>'
                  % ((cx + bx) / 2, (cy + by) / 2 - 0.4, html.escape(pin["num"])))
            if not sym.hide_names and pin["name"] != "~":
                a('<text x="%.2f" y="%.2f" font-size="1.0" fill="#334155" text-anchor="%s">%s</text>'
                  % (bx + (0.6 if pin["ang"] == 0 else -0.6), by + 0.35,
                     "start" if pin["ang"] == 0 else "end", html.escape(pin["name"])))

        # 位号 / 值
        a('<text x="%.2f" y="%.2f" font-size="1.15" fill="#1d4ed8" text-anchor="middle" font-weight="bold">%s</text>'
          % (inst["ref_x"], inst["ref_y"], html.escape(inst["ref"])))
        a('<text x="%.2f" y="%.2f" font-size="1.05" fill="#0f766e" text-anchor="middle">%s</text>'
          % (inst["val_x"], inst["val_y"], html.escape(inst["value"])))
        if inst["dnp"]:
            a('<line x1="%.2f" y1="%.2f" x2="%.2f" y2="%.2f" stroke="#dc2626" stroke-width="0.35"/>'
              % (x - 3, y - 3, x + 3, y + 3))

    # 导线
    for w in S.wires:
        a('<line x1="%.2f" y1="%.2f" x2="%.2f" y2="%.2f" stroke="#15803d" stroke-width="0.28"/>'
          % (w[0][0], w[0][1], w[1][0], w[1][1]))

    # 未连接
    for (x, y) in S.noconns:
        a('<line x1="%.2f" y1="%.2f" x2="%.2f" y2="%.2f" stroke="#dc2626" stroke-width="0.3"/>' % (x - 1, y - 1, x + 1, y + 1))
        a('<line x1="%.2f" y1="%.2f" x2="%.2f" y2="%.2f" stroke="#dc2626" stroke-width="0.3"/>' % (x - 1, y + 1, x + 1, y - 1))

    # 标签
    for lb in S.labels:
        tr = ' transform="rotate(-90 %.2f %.2f)"' % (lb["x"], lb["y"]) if lb["ang"] == 90 else ""
        anchor = "start" if lb["just"] == "left" else "end"
        a('<text x="%.2f" y="%.2f" font-size="1.05" fill="#7c3aed" text-anchor="%s"%s>%s</text>'
          % (lb["x"], lb["y"] - 0.5, anchor, tr, html.escape(lb["net"])))

    # 文本
    for t in S.texts:
        a('<text x="%.2f" y="%.2f" font-size="%.2f" fill="#111827"%s>%s</text>'
          % (t["x"], t["y"], t["size"], ' font-weight="bold"' if t["bold"] else "", html.escape(t["s"])))

    a('</g>')
    a('</svg>')
    return "\n".join(o)


# --------------------------------------------------------------------------
# main
# --------------------------------------------------------------------------


def main():
    errs = validate()
    sch = build_kicad()
    svg = build_svg()

    with open(os.path.join(HERE, PROJECT + ".kicad_sch"), "w", encoding="utf-8", newline="\n") as fp:
        fp.write(sch)
    with open(os.path.join(HERE, PROJECT + ".svg"), "w", encoding="utf-8", newline="\n") as fp:
        fp.write(svg)
    with open(os.path.join(HERE, PROJECT + "-bom.csv"), "w", encoding="utf-8-sig", newline="") as fp:
        w = csv.writer(fp)
        w.writerow(["位号", "规格", "封装", "数量", "备注", "不贴(DNP)"])
        for (ref, val, fp_, note, dnp) in S.bom:
            w.writerow([ref, val, fp_, 1, note, "是" if dnp else ""])

    print("元件 %d 个, 网络 %d 个, 导线 %d 段, 标签 %d 个"
          % (len(S.symbols), len(S.net_pins), len(S.wires), len(S.labels)))
    if errs:
        print("校验问题:")
        for e in errs:
            print("  -", e)
    else:
        print("校验通过：无单点网络、无重复位号")
    for net in sorted(S.net_pins):
        print("  %-12s %s" % (net, ", ".join("%s.%s" % (r, p) for r, p, _ in S.net_pins[net])))


if __name__ == "__main__":
    main()
