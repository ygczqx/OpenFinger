"""Write serial commands in small chunks.

The ESP32-S3 native USB-CDC receive buffer is tiny: a single ~350 byte WriteLine gets
truncated, so the firmware parses an incomplete command (observed as "command sent but
the config never changes and the device never reports status").
"""
from pathlib import Path

p = Path(__file__).resolve().parents[1] / "src" / "OpenFinger.Control" / "Core" / "FirmwareRuntimeTools.cs"
t = p.read_text(encoding="utf-8")

old = """    public static async Task SendSerialCommandAsync(string portName, string command, int timeoutMs = 3500)
    {
        await Task.Run(() =>
        {
            using var port = CreatePort(portName, timeoutMs);
            port.Open();
            port.WriteLine(command);
        });
    }
"""
new = """    public static async Task SendSerialCommandAsync(string portName, string command, int timeoutMs = 3500)
    {
        await Task.Run(() =>
        {
            using var port = CreatePort(portName, timeoutMs);
            port.Open();

            // ESP32-S3 原生 USB-CDC 的接收缓冲很小：一次 WriteLine 写入三四百字节会被截断，
            // 固件收到残缺命令（表现为"命令发出去了，但引脚配置不生效、也不回状态"）。
            // 分块写入，每块 Flush + 短暂等待，让固件来得及把数据读走。
            const int chunkSize = 48;
            for (var offset = 0; offset < command.Length; offset += chunkSize)
            {
                var length = Math.Min(chunkSize, command.Length - offset);
                port.Write(command.Substring(offset, length));
                port.BaseStream.Flush();
                Thread.Sleep(30);
            }

            port.Write("\\r\\n");
            port.BaseStream.Flush();
            Thread.Sleep(60);
        });
    }
"""
if t.count(old) != 1:
    raise SystemExit(f"anchor count={t.count(old)}")
p.write_text(t.replace(old, new, 1), encoding="utf-8")
print("chunked serial write patched")
