import socket, time, collections
s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
s.bind(("127.0.0.1", 39003))
s.settimeout(20)
end = time.time() + 20
count = 0
gaps = []
last = None
pres = collections.Counter()
changes = 0
prev = None
while time.time() < end:
    try:
        data, _ = s.recvfrom(4096)
    except socket.timeout:
        break
    text = data.decode("utf-8", "ignore").strip()
    if not text.startswith("OFRUNTIME"):
        continue
    parts = text.split(",")
    count += 1
    now = time.time()
    if last is not None:
        gaps.append(now - last)
    last = now
    p = parts[22]
    pres[p] += 1
    if prev is not None and p != prev:
        changes += 1
    prev = p

print("20 秒内 OFRUNTIME 帧数:", count, "≈ %.1f 帧/秒" % (count / 20.0))
if gaps:
    gaps_sorted = sorted(gaps)
    avg = sum(gaps) / len(gaps)
    p95 = gaps_sorted[int(len(gaps_sorted) * 0.95)] if len(gaps_sorted) > 1 else gaps[0]
    print("帧间隔: 平均 %.1f ms, 最大 %.0f ms, p95 %.0f ms" % (avg * 1000, max(gaps) * 1000, p95 * 1000))
print("right.present 取值分布:", dict(pres), " 变化次数:", changes)
