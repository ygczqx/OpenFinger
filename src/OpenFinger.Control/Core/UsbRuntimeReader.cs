using System.IO.Ports;

namespace OpenFinger.Control.Core;

/// <summary>
/// 从 USB 串口读取设备的实时数据帧（OFADC ...）。
/// 设备没连上 Wi-Fi 时，固件会把数据帧同时打到串口，这里读出来喂给同一套解析流程。
/// </summary>
public sealed class UsbRuntimeReader : IDisposable
{
    private readonly object _gate = new();
    private SerialPort? _port;
    private Thread? _thread;
    private volatile bool _running;
    private string _portName = string.Empty;

    /// <summary>每读到一行就回调（形如 "OFADC,..."）。</summary>
    public event Action<string, string>? LineReceived;   // (portName, line)

    public string CurrentPort
    {
        get
        {
            lock (_gate)
            {
                return _portName;
            }
        }
    }

    /// <summary>开始读取指定串口；已经在读同一个口就什么都不做。</summary>
    public void Start(string portName)
    {
        if (string.IsNullOrWhiteSpace(portName))
        {
            return;
        }

        lock (_gate)
        {
            if (_running && string.Equals(_portName, portName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        Stop();

        lock (_gate)
        {
            try
            {
                var port = new SerialPort(portName, 115200)
                {
                    ReadTimeout = 500,
                    NewLine = "\n",
                    DtrEnable = true,
                    RtsEnable = false
                };
                port.Open();

                _port = port;
                _portName = portName;
                _running = true;
                _thread = new Thread(ReadLoop) { IsBackground = true, Name = "OpenFinger-UsbRuntime" };
                _thread.Start();
            }
            catch
            {
                // 串口被别的程序占用等情况：直接放弃，不影响其它功能
                _running = false;
                _port = null;
                _portName = string.Empty;
            }
        }
    }

    public void Stop()
    {
        Thread? thread;
        SerialPort? port;

        lock (_gate)
        {
            _running = false;
            thread = _thread;
            port = _port;
            _thread = null;
            _port = null;
            _portName = string.Empty;
        }

        try
        {
            port?.Close();
            port?.Dispose();
        }
        catch
        {
        }

        try
        {
            thread?.Join(300);
        }
        catch
        {
        }
    }

    private void ReadLoop()
    {
        while (_running)
        {
            SerialPort? port;
            string name;

            lock (_gate)
            {
                port = _port;
                name = _portName;
            }

            if (port is null)
            {
                return;
            }

            try
            {
                var line = port.ReadLine();
                if (!string.IsNullOrWhiteSpace(line))
                {
                    LineReceived?.Invoke(name, line.Trim());
                }
            }
            catch (TimeoutException)
            {
                // 正常：这段时间没有数据
            }
            catch
            {
                // 设备被拔掉/端口失效：把状态清干净，让上层能重新打开（可能在新的 COM 口）
                lock (_gate)
                {
                    _running = false;
                    _portName = string.Empty;
                }

                try
                {
                    port.Dispose();
                }
                catch
                {
                }

                return;
            }
        }
    }

    public void Dispose() => Stop();
}
