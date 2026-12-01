#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""对生成的 .kicad_sch 做结构校验：S 表达式语法、库引用、引脚数、标签落点。"""
import re
import sys

path = sys.argv[1] if len(sys.argv) > 1 else "openfinger-s3.kicad_sch"
src = open(path, encoding="utf-8").read()

TOKEN = re.compile(r'"(?:[^"\\]|\\.)*"|\(|\)|[^\s()]+')
toks = TOKEN.findall(src)


def parse(i):
    assert toks[i] == "(", toks[i]
    out = []
    i += 1
    while toks[i] != ")":
        if toks[i] == "(":
            node, i = parse(i)
            out.append(node)
        else:
            out.append(toks[i])
            i += 1
    return out, i + 1


tree, end = parse(0)
assert end == len(toks), ("尾部多余 token", toks[end:end + 5])
print("S 表达式解析 OK, 顶层节点数:", len(tree))


def kids(node, name):
    return [c for c in node if isinstance(c, list) and c and c[0] == name]


def one(node, name):
    k = kids(node, name)
    return k[0] if k else None


libs = one(tree, "lib_symbols")
libnames = {c[1].strip('"') for c in libs if isinstance(c, list) and c[0] == "symbol"}
print("库符号:", len(libnames), sorted(libnames))

insts = kids(tree, "symbol")
print("元件实例:", len(insts))

bad = []
for s in insts:
    lid = one(s, "lib_id")[1].strip('"')
    if lid not in libnames:
        bad.append(("lib_missing", lid))
    refs = [c for c in s if isinstance(c, list) and c[0] == "property" and c[1] == '"Reference"']
    ref = refs[0][2].strip('"') if refs else "?"
    for need in ("at", "uuid", "instances", "property"):
        if one(s, need) is None:
            bad.append((ref, "missing " + need))
    libsym = [c for c in libs if isinstance(c, list) and c[0] == "symbol" and c[1].strip('"') == lid][0]
    lpins = sum(len(kids(sub, "pin")) for sub in kids(libsym, "symbol"))
    if lpins != len(kids(s, "pin")):
        bad.append((ref, "pin count", lpins, len(kids(s, "pin"))))
print("引用/结构问题:", bad if bad else "无")

wires = kids(tree, "wire")
labels = kids(tree, "label")
ends = set()
for w in wires:
    for xy in kids(one(w, "pts"), "xy"):
        ends.add((float(xy[1]), float(xy[2])))
dang = []
for l in labels:
    at = one(l, "at")
    p = (float(at[1]), float(at[2]))
    if p not in ends:
        dang.append((l[1], p))
print("wire=%d label=%d text=%d nc=%d" % (len(wires), len(labels), len(kids(tree, "text")), len(kids(tree, "no_connect"))))
print("标签未落在导线端点:", dang if dang else "无")
print("sheet_instances:", one(tree, "sheet_instances") is not None)
print("paper:", one(tree, "paper"))
