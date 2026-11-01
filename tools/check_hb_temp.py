import socket, time, re
s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
s.bind(("0.0.0.0", 39001))
s.settimeout(12)
end = time.time() + 12
seen = 0
temp = None
src = None
while time.time() < end:
    try:
        data, addr = s.recvfrom(4096)
    except socket.timeout:
        break
    text = data.decode("utf-8", "ignore").strip()
    if text.startswith("OFHB"):
        seen += 1
        m = re.search(r'"chip_temp_c":(-?\d+)', text)
        if m:
            temp = m.group(1); src = addr[0]
        if seen >= 2:
            break
print("收到 OFHB 心跳:", seen, " 来源:", src, " chip_temp_c =", temp)
