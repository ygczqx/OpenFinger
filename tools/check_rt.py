import socket, time
s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
s.bind(("127.0.0.1", 39003))
s.settimeout(15)
total = 0; with_splay = 0; sample = None; tail = None
end = time.time() + 15
while time.time() < end:
    try:
        data, _ = s.recvfrom(4096)
    except socket.timeout:
        break
    text = data.decode("utf-8", "ignore").strip()
    if not text.startswith("OFRUNTIME"):
        continue
    total += 1
    if ",S," in text:
        with_splay += 1
        if sample is None:
            sample = text
        tail = text
print("收到 OFRUNTIME:", total, "  带 S 块:", with_splay)
if sample:
    print("首条(尾部):", sample[-110:])
    print("末条(尾部):", tail[-110:])
else:
    print("没有 S 块（说明 GUI 还没拿到 IMU 四元数）")
