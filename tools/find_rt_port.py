import socket, re
s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
# 驱动用的端口一般是 39571/39570 之类，先列出配置
import glob, json, os
cfg = os.path.expandvars(r"%LOCALAPPDATA%\OpenFinger\openfinger_control.json")
port = None
if os.path.exists(cfg):
    try:
        data = json.load(open(cfg, encoding="utf-8"))
        port = data.get("runtimePort") or data.get("runtime", {}).get("port")
    except Exception as e:
        print("配置读取失败", e)
print("运行时端口:", port)
