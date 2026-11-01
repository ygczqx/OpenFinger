import socket, time
s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
s.bind(("127.0.0.1", 39003))
s.settimeout(12)
end = time.time() + 12
line = None
while time.time() < end:
    try:
        data, _ = s.recvfrom(4096)
    except socket.timeout:
        break
    text = data.decode("utf-8", "ignore").strip()
    if text.startswith("OFRUNTIME"):
        line = text
        break
if line is None:
    print("没收到 OFRUNTIME")
else:
    parts = line.split(",")
    print("字段数:", len(parts), " left.present=", parts[3], " left.stale=", parts[4], " right.present=", parts[22], " right.stale=", parts[23])
    print("splay 段:", ",".join(parts[-10:]))
