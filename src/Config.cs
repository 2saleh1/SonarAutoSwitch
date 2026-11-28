using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SonarAutoSwitch
{
    public class AppConfig
    {
        private static readonly object _fileLock = new object();

        public List<string> PriorityDevices { get; set; }
        public string DefaultDevice { get; set; }
        public bool ShowNotifications { get; set; }
        public bool AutoStartWithWindows { get; set; }
        public List<string> Channels { get; set; }
        public bool IncludeMonitoring { get; set; }

        public AppConfig()
        {
            PriorityDevices = new List<string> { "TOZO" };
            DefaultDevice = "HyperX";
            ShowNotifications = false;
            AutoStartWithWindows = true;
            Channels = new List<string> { "game", "chat", "media", "aux" };
            IncludeMonitoring = true;
        }

        public static string GetConfigPath()
        {
            string overrideDir = Environment.GetEnvironmentVariable("SONAR_AUTOSWITCH_CONFIG_DIR");
            string dir = !string.IsNullOrWhiteSpace(overrideDir)
                ? overrideDir.Trim()
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SonarAutoSwitch");
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            return Path.Combine(dir, "config.json");
        }

        public static AppConfig Load()
        {
            return Load(GetConfigPath());
        }

        public static AppConfig Load(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return new AppConfig();
            }

            lock (_fileLock)
            {
                if (!File.Exists(path))
                {
                    var cfg = new AppConfig();
                    cfg.Save(path);
                    return cfg;
                }

                try
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    return LoadFromJson(json);
                }
                catch
                {
                    return new AppConfig();
                }
            }
        }

        public void Save()
        {
            Save(GetConfigPath());
        }

        public void Save(string path)
        {
            if (string.IsNullOrEmpty(path)) return;

            string json = ToJson();

            lock (_fileLock)
            {
                string tempPath = null;
                try
                {
                    string dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    string fileName = Path.GetFileName(path);
                    tempPath = Path.Combine(dir ?? "", fileName + "." + Guid.NewGuid().ToString("N") + ".tmp");
                    File.WriteAllText(tempPath, json, new UTF8Encoding(false));

                    if (File.Exists(path))
                    {
                        try
                        {
                            File.Replace(tempPath, path, null, true);
                        }
                        catch
                        {
                            File.Delete(path);
                            File.Move(tempPath, path);
                        }
                    }
                    else
                    {
                        File.Move(tempPath, path);
                    }
                }
                catch { }
                finally
                {
                    if (!string.IsNullOrEmpty(tempPath))
                    {
                        try
                        {
                            if (File.Exists(tempPath))
                            {
                                File.Delete(tempPath);
                            }
                        }
                        catch { }
                    }
                }
            }
        }

        public string ToJson()
        {
            var priorities = PriorityDevices ?? new List<string>();
            var channels = Channels ?? new List<string>();

            var sb = new StringBuilder();
            sb.AppendLine("{");

            sb.AppendLine("  \"priorityDevices\": [");
            for (int i = 0; i < priorities.Count; i++)
            {
                string comma = (i < priorities.Count - 1) ? "," : "";
                sb.AppendFormat("    \"{0}\"{1}\r\n", EscapeJson(priorities[i] ?? ""), comma);
            }
            sb.AppendLine("  ],");

            sb.AppendFormat("  \"defaultDevice\": \"{0}\",\r\n", EscapeJson(DefaultDevice ?? ""));
            sb.AppendFormat("  \"showNotifications\": {0},\r\n", ShowNotifications ? "true" : "false");
            sb.AppendFormat("  \"autoStartWithWindows\": {0},\r\n", AutoStartWithWindows ? "true" : "false");

            sb.AppendLine("  \"channels\": [");
            for (int i = 0; i < channels.Count; i++)
            {
                string comma = (i < channels.Count - 1) ? "," : "";
                sb.AppendFormat("    \"{0}\"{1}\r\n", EscapeJson(channels[i] ?? ""), comma);
            }
            sb.AppendLine("  ],");

            sb.AppendFormat("  \"includeMonitoring\": {0}\r\n", IncludeMonitoring ? "true" : "false");
            sb.AppendLine("}");

            return sb.ToString();
        }

        public static AppConfig LoadFromJson(string json)
        {
            var cfg = new AppConfig();
            if (string.IsNullOrWhiteSpace(json))
            {
                return cfg;
            }

            try
            {
                var cursor = new JsonCursor(json);
                cursor.SkipWhitespace();
                if (!cursor.TryConsume('{'))
                {
                    return cfg;
                }

                while (!cursor.IsAtEnd)
                {
                    cursor.SkipWhitespace();
                    if (cursor.TryConsume('}'))
                    {
                        break;
                    }

                    string key = cursor.ReadString();
                    if (key == null)
                    {
                        break;
                    }

                    cursor.SkipWhitespace();
                    if (!cursor.TryConsume(':'))
                    {
                        break;
                    }

                    cursor.SkipWhitespace();

                    if (key == "priorityDevices")
                    {
                        if (cursor.Peek() == '[')
                        {
                            List<string> parsed = cursor.ReadStringArray();
                            if (parsed != null)
                            {
                                cfg.PriorityDevices = parsed;
                            }
                        }
                        else
                        {
                            cursor.SkipValue(0);
                        }
                    }
                    else if (key == "defaultDevice")
                    {
                        if (cursor.Peek() == '"')
                        {
                            string val = cursor.ReadString();
                            if (val != null)
                            {
                                cfg.DefaultDevice = val;
                            }
                        }
                        else
                        {
                            cursor.SkipValue(0);
                        }
                    }
                    else if (key == "showNotifications")
                    {
                        bool b;
                        if (cursor.TryReadBool(out b))
                        {
                            cfg.ShowNotifications = b;
                        }
                        else
                        {
                            cursor.SkipValue(0);
                        }
                    }
                    else if (key == "autoStartWithWindows")
                    {
                        bool b;
                        if (cursor.TryReadBool(out b))
                        {
                            cfg.AutoStartWithWindows = b;
                        }
                        else
                        {
                            cursor.SkipValue(0);
                        }
                    }
                    else if (key == "channels")
                    {
                        if (cursor.Peek() == '[')
                        {
                            List<string> parsed = cursor.ReadStringArray();
                            if (parsed != null)
                            {
                                cfg.Channels = parsed;
                            }
                        }
                        else
                        {
                            cursor.SkipValue(0);
                        }
                    }
                    else if (key == "includeMonitoring")
                    {
                        bool b;
                        if (cursor.TryReadBool(out b))
                        {
                            cfg.IncludeMonitoring = b;
                        }
                        else
                        {
                            cursor.SkipValue(0);
                        }
                    }
                    else
                    {
                        cursor.SkipValue(0);
                    }

                    cursor.SkipWhitespace();
                    if (cursor.TryConsume(','))
                    {
                        continue;
                    }
                    if (cursor.TryConsume('}'))
                    {
                        break;
                    }
                    break;
                }
            }
            catch
            {
                return new AppConfig();
            }

            return cfg;
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";

            var sb = new StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '\\':
                        sb.Append("\\\\");
                        break;
                    case '"':
                        sb.Append("\\\"");
                        break;
                    case '\b':
                        sb.Append("\\b");
                        break;
                    case '\f':
                        sb.Append("\\f");
                        break;
                    case '\n':
                        sb.Append("\\n");
                        break;
                    case '\r':
                        sb.Append("\\r");
                        break;
                    case '\t':
                        sb.Append("\\t");
                        break;
                    default:
                        if (c < 0x20)
                        {
                            sb.AppendFormat("\\u{0:x4}", (int)c);
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }

            return sb.ToString();
        }

        private sealed class JsonCursor
        {
            private readonly string _json;
            private int _pos;

            public JsonCursor(string json)
            {
                _json = json ?? "";
                _pos = 0;
                if (_json.Length > 0 && _json[0] == '\uFEFF')
                {
                    _pos = 1;
                }
            }

            public bool IsAtEnd
            {
                get { return _pos >= _json.Length; }
            }

            public char Peek()
            {
                return _pos < _json.Length ? _json[_pos] : '\0';
            }

            public void SkipWhitespace()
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

            public bool TryConsume(char expected)
            {
                if (_pos < _json.Length && _json[_pos] == expected)
                {
                    _pos++;
                    return true;
                }
                return false;
            }

            public string ReadString()
            {
                if (_pos >= _json.Length || _json[_pos] != '"')
                {
                    return null;
                }

                _pos++; // consume opening quote
                var sb = new StringBuilder();

                while (_pos < _json.Length)
                {
                    char c = _json[_pos++];
                    if (c == '"')
                    {
                        return sb.ToString();
                    }
                    if (c == '\\')
                    {
                        if (_pos >= _json.Length)
                        {
                            return null;
                        }

                        char esc = _json[_pos++];
                        switch (esc)
                        {
                            case '"':
                                sb.Append('"');
                                break;
                            case '\\':
                                sb.Append('\\');
                                break;
                            case '/':
                                sb.Append('/');
                                break;
                            case 'b':
                                sb.Append('\b');
                                break;
                            case 'f':
                                sb.Append('\f');
                                break;
                            case 'n':
                                sb.Append('\n');
                                break;
                            case 'r':
                                sb.Append('\r');
                                break;
                            case 't':
                                sb.Append('\t');
                                break;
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

            public bool TryReadBool(out bool value)
            {
                value = false;
                SkipWhitespace();

                if (MatchesToken("true"))
                {
                    _pos += 4;
                    value = true;
                    return true;
                }

                if (MatchesToken("false"))
                {
                    _pos += 5;
                    value = false;
                    return true;
                }

                return false;
            }

            public List<string> ReadStringArray()
            {
                if (!TryConsume('['))
                {
                    return null;
                }

                var list = new List<string>();

                while (!IsAtEnd)
                {
                    SkipWhitespace();
                    if (TryConsume(']'))
                    {
                        break;
                    }

                    if (Peek() == '"')
                    {
                        string item = ReadString();
                        if (item == null)
                        {
                            break;
                        }
                        if (!string.IsNullOrEmpty(item))
                        {
                            list.Add(item);
                        }
                    }
                    else
                    {
                        SkipValue(0);
                    }

                    SkipWhitespace();
                    if (TryConsume(','))
                    {
                        continue;
                    }
                    if (TryConsume(']'))
                    {
                        break;
                    }
                    break;
                }

                return list;
            }

            public void SkipValue(int depth)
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

            private bool MatchesToken(string literal)
            {
                if (_pos + literal.Length > _json.Length) return false;

                for (int i = 0; i < literal.Length; i++)
                {
                    if (char.ToLowerInvariant(_json[_pos + i]) != literal[i])
                    {
                        return false;
                    }
                }

                int end = _pos + literal.Length;
                if (end < _json.Length)
                {
                    char next = _json[end];
                    if (char.IsLetterOrDigit(next) || next == '_')
                    {
                        return false;
                    }
                }

                return true;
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
