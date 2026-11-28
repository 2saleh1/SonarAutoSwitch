using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;

namespace SonarAutoSwitch
{
    public sealed class SonarStatusSnapshot
    {
        public bool IsProcessRunning { get; private set; }
        public bool IsConnected { get; private set; }
        public int Port { get; private set; }
        public DateTime CheckedAtUtc { get; private set; }
        public string StatusText { get; private set; }

        public SonarStatusSnapshot(bool isProcessRunning, bool isConnected, int port, DateTime checkedAtUtc, string statusText)
        {
            IsProcessRunning = isProcessRunning;
            IsConnected = isConnected;
            Port = port;
            CheckedAtUtc = checkedAtUtc;
            StatusText = statusText ?? "";
        }
    }

    public class SonarClient
    {
        private const int AF_INET = 2; // IPv4
        private const uint ERROR_INSUFFICIENT_BUFFER = 122;
        private const long MaxLogBytes = 2L * 1024L * 1024L;

        private enum TCP_TABLE_CLASS
        {
            TCP_TABLE_BASIC_LISTENER,
            TCP_TABLE_BASIC_CONNECTIONS,
            TCP_TABLE_BASIC_ALL,
            TCP_TABLE_OWNER_PID_LISTENER,
            TCP_TABLE_OWNER_PID_CONNECTIONS,
            TCP_TABLE_OWNER_PID_ALL,
            TCP_TABLE_OWNER_MODULE_LISTENER,
            TCP_TABLE_OWNER_MODULE_CONNECTIONS,
            TCP_TABLE_OWNER_MODULE_ALL
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MIB_TCPROW_OWNER_PID
        {
            public uint state;
            public uint localAddr;
            public byte localPort1;
            public byte localPort2;
            public byte localPort3;
            public byte localPort4;
            public uint remoteAddr;
            public byte remotePort1;
            public byte remotePort2;
            public byte remotePort3;
            public byte remotePort4;
            public int owningPid;

            public ushort LocalPort
            {
                get { return (ushort)((localPort1 << 8) | localPort2); }
            }
        }

        [DllImport("iphlpapi.dll", SetLastError = true)]
        private static extern uint GetExtendedTcpTable(
            IntPtr pTcpTable,
            ref int pdwSize,
            bool bOrder,
            int ulAf,
            TCP_TABLE_CLASS TableClass,
            uint Reserved);

        private static readonly object _logLock = new object();
        private static readonly object _statusLock = new object();
        private static SonarStatusSnapshot _lastStatus = new SonarStatusSnapshot(
            false,
            false,
            -1,
            DateTime.MinValue,
            "Sonar not detected");

        public static SonarStatusSnapshot LastStatus
        {
            get
            {
                lock (_statusLock)
                {
                    return _lastStatus;
                }
            }
        }

        public static string LogPath
        {
            get
            {
                lock (_logLock)
                {
                    string overrideDir = Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR");
                    string dir = !string.IsNullOrWhiteSpace(overrideDir)
                        ? overrideDir.Trim()
                        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SonarAutoSwitch");
                    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    return Path.Combine(dir, "sonar_autoswitch.log");
                }
            }
        }

        public static void Log(string message)
        {
            lock (_logLock)
            {
                try
                {
                    string path = LogPath;
                    if (File.Exists(path))
                    {
                        var info = new FileInfo(path);
                        if (info.Length > MaxLogBytes)
                        {
                            string backupPath = path + ".1";
                            if (File.Exists(backupPath))
                            {
                                File.Delete(backupPath);
                            }
                            File.Move(path, backupPath);
                        }
                    }

                    string line = string.Format("[{0:yyyy-MM-dd HH:mm:ss}] {1}", DateTime.Now, message ?? "");
                    File.AppendAllText(path, line + Environment.NewLine, new UTF8Encoding(false));
                }
                catch { }
            }
        }

        public static SonarStatusSnapshot GetActiveSonarStatus()
        {
            try
            {
                HashSet<int> pids = GetSonarProcessIds();
                if (pids.Count == 0)
                {
                    return UpdateLastStatus(false, false, -1);
                }

                int port = ProbePortForPids(pids);
                if (port > 0)
                {
                    return UpdateLastStatus(true, true, port);
                }

                return UpdateLastStatus(true, false, -1);
            }
            catch (Exception ex)
            {
                Log("Error checking Sonar status: " + ex.Message);
                return UpdateLastStatus(false, false, -1);
            }
        }

        public static int GetSonarPort()
        {
            try
            {
                HashSet<int> pids = GetSonarProcessIds();
                if (pids.Count == 0)
                {
                    UpdateLastStatus(false, false, -1);
                    return -1;
                }

                int port = ProbePortForPids(pids);
                if (port > 0)
                {
                    UpdateLastStatus(true, true, port);
                    return port;
                }

                UpdateLastStatus(true, false, -1);
            }
            catch (Exception ex)
            {
                Log("Error resolving Sonar port: " + ex.Message);
            }

            return -1;
        }

        private static SonarStatusSnapshot UpdateLastStatus(bool processRunning, bool connected, int port)
        {
            string text;
            if (!processRunning)
            {
                text = "Sonar not detected";
            }
            else if (connected && port > 0)
            {
                text = string.Format("Connected (Port {0})", port);
            }
            else
            {
                text = "Sonar running (API starting/unavailable)";
            }

            var snapshot = new SonarStatusSnapshot(processRunning, connected, port, DateTime.UtcNow, text);
            lock (_statusLock)
            {
                _lastStatus = snapshot;
            }
            return snapshot;
        }

        private static HashSet<int> GetSonarProcessIds()
        {
            var pids = new HashSet<int>();
            Process[] procs = Process.GetProcessesByName("SteelSeriesSonar");
            try
            {
                for (int i = 0; i < procs.Length; i++)
                {
                    try
                    {
                        pids.Add(procs[i].Id);
                    }
                    catch { }
                }
            }
            finally
            {
                for (int i = 0; i < procs.Length; i++)
                {
                    if (procs[i] != null)
                    {
                        try
                        {
                            procs[i].Dispose();
                        }
                        catch { }
                    }
                }
            }
            return pids;
        }

        private static int ProbePortForPids(HashSet<int> pids)
        {
            if (pids == null || pids.Count == 0) return -1;

            var loopbackPorts = new List<int>();
            var anyAddrPorts = new List<int>();
            var seenLoopback = new HashSet<int>();
            var seenAnyAddr = new HashSet<int>();

            int bufferSize = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref bufferSize, false, AF_INET, TCP_TABLE_CLASS.TCP_TABLE_OWNER_PID_LISTENER, 0);
            if (bufferSize <= 0) return -1;

            IntPtr tcpTablePtr = IntPtr.Zero;
            try
            {
                uint ret = ERROR_INSUFFICIENT_BUFFER;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    if (tcpTablePtr != IntPtr.Zero)
                    {
                        Marshal.FreeHGlobal(tcpTablePtr);
                        tcpTablePtr = IntPtr.Zero;
                    }

                    if (bufferSize <= 0) return -1;
                    tcpTablePtr = Marshal.AllocHGlobal(bufferSize);
                    ret = GetExtendedTcpTable(tcpTablePtr, ref bufferSize, false, AF_INET, TCP_TABLE_CLASS.TCP_TABLE_OWNER_PID_LISTENER, 0);
                    if (ret == 0)
                    {
                        break;
                    }
                    if (ret != ERROR_INSUFFICIENT_BUFFER)
                    {
                        return -1;
                    }
                }

                if (ret != 0 || tcpTablePtr == IntPtr.Zero || bufferSize < 4)
                {
                    return -1;
                }

                int numEntries = Marshal.ReadInt32(tcpTablePtr);
                if (numEntries <= 0) return -1;

                int rowSize = Marshal.SizeOf(typeof(MIB_TCPROW_OWNER_PID));
                if (rowSize <= 0) return -1;

                long availableRows = (bufferSize - 4L) / rowSize;
                int safeEntries = numEntries;
                if ((long)safeEntries > availableRows)
                {
                    safeEntries = (int)availableRows;
                }

                IntPtr rowPtr = (IntPtr)((long)tcpTablePtr + 4L);

                for (int i = 0; i < safeEntries; i++)
                {
                    MIB_TCPROW_OWNER_PID row = (MIB_TCPROW_OWNER_PID)Marshal.PtrToStructure(rowPtr, typeof(MIB_TCPROW_OWNER_PID));
                    if (pids.Contains(row.owningPid))
                    {
                        int port = row.LocalPort;
                        if (port > 0)
                        {
                            byte[] ipBytes = BitConverter.GetBytes(row.localAddr);
                            if (ipBytes[0] == 127 && ipBytes[1] == 0 && ipBytes[2] == 0 && ipBytes[3] == 1)
                            {
                                if (seenLoopback.Add(port))
                                {
                                    loopbackPorts.Add(port);
                                }
                            }
                            else if (row.localAddr == 0)
                            {
                                if (seenAnyAddr.Add(port))
                                {
                                    anyAddrPorts.Add(port);
                                }
                            }
                        }
                    }
                    rowPtr = (IntPtr)((long)rowPtr + rowSize);
                }
            }
            finally
            {
                if (tcpTablePtr != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(tcpTablePtr);
                }
            }

            var tested = new HashSet<int>();
            for (int i = 0; i < loopbackPorts.Count; i++)
            {
                int port = loopbackPorts[i];
                if (tested.Add(port) && TestSonarApi(port))
                {
                    return port;
                }
            }

            for (int i = 0; i < anyAddrPorts.Count; i++)
            {
                int port = anyAddrPorts[i];
                if (tested.Add(port) && TestSonarApi(port))
                {
                    return port;
                }
            }

            return -1;
        }

        private static HttpWebRequest CreateRequest(string url, string method, int timeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = method;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.Proxy = null;
            req.KeepAlive = false;
            return req;
        }

        public static bool TestSonarApi(int port)
        {
            if (port <= 0) return false;

            try
            {
                HttpWebRequest req = CreateRequest("http://127.0.0.1:" + port + "/classicRedirections", "GET", 800);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    return resp.StatusCode == HttpStatusCode.OK;
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool SendPut(int port, string endpoint)
        {
            if (port <= 0 || string.IsNullOrEmpty(endpoint)) return false;

            try
            {
                HttpWebRequest req = CreateRequest("http://127.0.0.1:" + port + endpoint, "PUT", 1500);
                req.ContentLength = 0;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    return resp.StatusCode == HttpStatusCode.OK;
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool IsSonarMatching(int port, string targetDeviceId, List<string> channels)
        {
            if (port <= 0 || string.IsNullOrEmpty(targetDeviceId) || channels == null)
            {
                return false;
            }

            try
            {
                HttpWebRequest req = CreateRequest("http://127.0.0.1:" + port + "/classicRedirections", "GET", 1000);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    if (resp.StatusCode != HttpStatusCode.OK) return false;

                    Stream stream = resp.GetResponseStream();
                    if (stream == null) return false;

                    using (StreamReader sr = new StreamReader(stream))
                    {
                        string body = sr.ReadToEnd();
                        return IsSonarMatchingJson(body, targetDeviceId, channels);
                    }
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool IsSonarMatchingJson(string jsonBody, string targetDeviceId, IEnumerable<string> channels)
        {
            if (string.IsNullOrWhiteSpace(jsonBody) || string.IsNullOrEmpty(targetDeviceId) || channels == null)
            {
                return false;
            }

            var requiredChannels = new List<string>();
            foreach (string ch in channels)
            {
                if (!string.IsNullOrEmpty(ch))
                {
                    requiredChannels.Add(ch);
                }
            }

            if (requiredChannels.Count == 0)
            {
                return true;
            }

            var channelDeviceMap = ParseRedirectionDeviceMap(jsonBody);
            if (channelDeviceMap.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < requiredChannels.Count; i++)
            {
                string ch = requiredChannels[i];
                string actualDeviceId;
                if (!channelDeviceMap.TryGetValue(ch, out actualDeviceId))
                {
                    return false;
                }

                if (!string.Equals(actualDeviceId, targetDeviceId, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }

        public static bool SwitchChannels(int port, string deviceId, string deviceName, List<string> channels, bool includeMonitoring)
        {
            if (port <= 0 || string.IsNullOrEmpty(deviceId) || channels == null)
            {
                return false;
            }

            bool allOk = true;
            string displayLabel = !string.IsNullOrEmpty(deviceName) ? deviceName : deviceId;

            for (int i = 0; i < channels.Count; i++)
            {
                string ch = channels[i];
                if (string.IsNullOrEmpty(ch)) continue;

                bool ok = SendPut(port, "/classicRedirections/" + ch + "/deviceId/" + deviceId);
                if (!ok) allOk = false;
            }

            if (includeMonitoring)
            {
                bool monOk = SendPut(port, "/streamRedirections/monitoring/deviceId/" + deviceId);
                if (!monOk) allOk = false;
            }

            if (allOk)
            {
                UpdateLastStatus(true, true, port);
                Log(string.Format("Successfully switched Sonar output to: {0} ({1})", displayLabel, deviceId));
            }
            else
            {
                Log(string.Format("Partial failure switching Sonar channels to: {0}", displayLabel));
            }

            return allOk;
        }

        public static bool SwitchAllChannels(int port, string deviceId, List<string> channels, bool includeMonitoring)
        {
            return SwitchChannels(port, deviceId, deviceId, channels, includeMonitoring);
        }

        private static Dictionary<string, string> ParseRedirectionDeviceMap(string json)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var scanner = new RedirectionJsonScanner(json);
            scanner.CollectTopLevelRedirections(map);
            return map;
        }

        private sealed class RedirectionJsonScanner
        {
            private readonly string _json;
            private int _pos;

            public RedirectionJsonScanner(string json)
            {
                _json = json ?? "";
                _pos = 0;
                if (_json.Length > 0 && _json[0] == '\uFEFF')
                {
                    _pos = 1;
                }
            }

            public void CollectTopLevelRedirections(Dictionary<string, string> map)
            {
                SkipWhitespace();
                if (IsAtEnd) return;

                char first = Peek();
                if (first == '[')
                {
                    _pos++;
                    while (!IsAtEnd)
                    {
                        SkipWhitespace();
                        if (TryConsume(']')) break;

                        if (Peek() == '{')
                        {
                            ReadRedirectionObject(map);
                        }
                        else
                        {
                            SkipValue(0);
                        }

                        SkipWhitespace();
                        if (TryConsume(',')) continue;
                        if (TryConsume(']')) break;
                        break;
                    }
                }
                else if (first == '{')
                {
                    ReadRedirectionObject(map);
                }
            }

            private void ReadRedirectionObject(Dictionary<string, string> map)
            {
                if (!TryConsume('{')) return;

                string idVal = null;
                string deviceIdVal = null;

                while (!IsAtEnd)
                {
                    SkipWhitespace();
                    if (TryConsume('}')) break;

                    string key = ReadString();
                    if (key == null) break;

                    SkipWhitespace();
                    if (!TryConsume(':')) break;

                    SkipWhitespace();

                    if (string.Equals(key, "id", StringComparison.OrdinalIgnoreCase))
                    {
                        if (Peek() == '"') idVal = ReadString();
                        else SkipValue(0);
                    }
                    else if (string.Equals(key, "deviceId", StringComparison.OrdinalIgnoreCase))
                    {
                        if (Peek() == '"') deviceIdVal = ReadString();
                        else SkipValue(0);
                    }
                    else
                    {
                        SkipValue(0);
                    }

                    SkipWhitespace();
                    if (TryConsume(',')) continue;
                    if (TryConsume('}')) break;
                    break;
                }

                if (!string.IsNullOrEmpty(idVal) && deviceIdVal != null)
                {
                    map[idVal] = deviceIdVal;
                }
            }

            private bool IsAtEnd
            {
                get { return _pos >= _json.Length; }
            }

            private char Peek()
            {
                return _pos < _json.Length ? _json[_pos] : '\0';
            }

            private void SkipWhitespace()
            {
                while (_pos < _json.Length)
                {
                    char c = _json[_pos];
                    if (c == ' ' || c == '\t' || c == '\r' || c == '\n')
                    {
                        _pos++;
                    }
                    else
                    {
                        break;
                    }
                }
            }

            private bool TryConsume(char expected)
            {
                if (_pos < _json.Length && _json[_pos] == expected)
                {
                    _pos++;
                    return true;
                }
                return false;
            }

            private string ReadString()
            {
                if (_pos >= _json.Length || _json[_pos] != '"') return null;

                _pos++;
                var sb = new StringBuilder();

                while (_pos < _json.Length)
                {
                    char c = _json[_pos++];
                    if (c == '"') return sb.ToString();

                    if (c == '\\')
                    {
                        if (_pos >= _json.Length) return null;
                        char esc = _json[_pos++];
                        switch (esc)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                int code;
                                if (_pos + 4 <= _json.Length && TryParseHex4(_json, _pos, out code))
                                {
                                    sb.Append((char)code);
                                    _pos += 4;
                                }
                                else
                                {
                                    sb.Append("\\u");
                                }
                                break;
                            default:
                                sb.Append('\\');
                                sb.Append(esc);
                                break;
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }

                return null;
            }

            private void SkipValue(int depth)
            {
                if (depth > 64)
                {
                    _pos = _json.Length;
                    return;
                }

                SkipWhitespace();
                if (IsAtEnd) return;

                char c = Peek();
                if (c == '"')
                {
                    ReadString();
                    return;
                }

                if (c == '{')
                {
                    _pos++;
                    while (!IsAtEnd)
                    {
                        SkipWhitespace();
                        if (TryConsume('}')) return;

                        if (Peek() == '"')
                        {
                            if (ReadString() == null) return;
                        }
                        else
                        {
                            SkipValue(depth + 1);
                        }

                        SkipWhitespace();
                        if (TryConsume(':'))
                        {
                            SkipWhitespace();
                            SkipValue(depth + 1);
                        }

                        SkipWhitespace();
                        if (TryConsume(',')) continue;
                        if (TryConsume('}')) return;
                        return;
                    }
                    return;
                }

                if (c == '[')
                {
                    _pos++;
                    while (!IsAtEnd)
                    {
                        SkipWhitespace();
                        if (TryConsume(']')) return;

                        SkipValue(depth + 1);

                        SkipWhitespace();
                        if (TryConsume(',')) continue;
                        if (TryConsume(']')) return;
                        return;
                    }
                    return;
                }

                while (_pos < _json.Length)
                {
                    char ch = _json[_pos];
                    if (ch == ',' || ch == ']' || ch == '}' ||
                        ch == ' ' || ch == '\t' || ch == '\r' || ch == '\n')
                    {
                        break;
                    }
                    _pos++;
                }
            }

            private static bool TryParseHex4(string s, int start, out int value)
            {
                value = 0;
                for (int i = 0; i < 4; i++)
                {
                    char c = s[start + i];
                    int digit;
                    if (c >= '0' && c <= '9') digit = c - '0';
                    else if (c >= 'a' && c <= 'f') digit = 10 + (c - 'a');
                    else if (c >= 'A' && c <= 'F') digit = 10 + (c - 'A');
                    else return false;

                    value = (value << 4) | digit;
                }
                return true;
            }
        }
    }
}
