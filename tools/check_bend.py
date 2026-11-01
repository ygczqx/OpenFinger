import socket, time
s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
s.bind(("127.0.0.1", 39003))
s.settimeout(10)
end = time.time() + 10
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
    p = line.split(",")
    print("right.present =", p[22], " right.stale =", p[23])
    print("右手 5 指 bend =", p[24:29])
    print("左手 5 指 bend =", p[5:10])
    print("splay 段 =", p[-10:])
