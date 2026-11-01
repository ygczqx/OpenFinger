import socket, json, re, sys
s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
s.bind(("0.0.0.0", 39001))
s.settimeout(12)
found = False
try:
    for _ in range(40):
        data, addr = s.recvfrom(4096)
        text = data.decode("utf-8", "ignore").strip()
        if text.startswith("OFHB"):
            found = True
            m = re.search(r'"chip_temp_c":(-?\d+)', text)
            h = re.search(r'"host_active":(\w+)', text)
            print("OFHB 来自", addr[0], "长度", len(text))
            print("  chip_temp_c =", m.group(1) if m else "缺失")
            print("  host_active =", h.group(1) if h else "缺失")
            break
except socket.timeout:
    pass
if not found:
    print("12 秒内没有收到 OFHB 心跳")
