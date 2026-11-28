using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SonarAutoSwitch
{
    public class AudioDeviceInfo
    {
        private string _selectableLabel;
        private string _selectorValue;

        public string Id { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public int DeviceState { get; set; }
        public string InstanceId { get; set; }
        public string EnumeratorName { get; set; }
        public string HardwareId { get; set; }

        public AudioDeviceInfo()
        {
            Id = "";
            Name = "";
            Description = "";
            InstanceId = "";
            EnumeratorName = "";
            HardwareId = "";
        }

        public int State
        {
            get { return DeviceState; }
            set { DeviceState = value; }
        }

        public bool IsActive
        {
            get { return DeviceState == 0x1; }
        }

        public bool IsUnplugged
        {
            get { return DeviceState == 0x8; }
        }

        public bool IsDisabled
        {
            get { return (DeviceState & 0x2) != 0; }
        }

        public bool IsNotPresent
        {
            get { return (DeviceState & 0x4) != 0; }
        }

        public bool IsMasked
        {
            get { return (DeviceState & unchecked((int)0xF0000000)) != 0; }
        }

        public string DisplayName
        {
            get
            {
                string trimmedName = string.IsNullOrWhiteSpace(Name) ? "" : Name.Trim();
                string trimmedDesc = string.IsNullOrWhiteSpace(Description) ? "" : Description.Trim();

                if (string.IsNullOrEmpty(trimmedName))
                {
                    return !string.IsNullOrEmpty(trimmedDesc) ? trimmedDesc : "Unknown Device";
                }
                if (string.IsNullOrEmpty(trimmedDesc) || string.Equals(trimmedDesc, trimmedName, StringComparison.OrdinalIgnoreCase))
                {
                    return trimmedName;
                }
                return string.Format("{0} ({1})", trimmedName, trimmedDesc);
            }
        }

        public string SelectableLabel
        {
            get { return !string.IsNullOrEmpty(_selectableLabel) ? _selectableLabel : DisplayName; }
            set { _selectableLabel = value; }
        }

        public string SelectorValue
        {
            get { return !string.IsNullOrEmpty(_selectorValue) ? _selectorValue : DisplayName; }
            set { _selectorValue = value; }
        }

        public override string ToString()
        {
            return SelectableLabel;
        }

        internal AudioDeviceInfo Clone()
        {
            var copy = new AudioDeviceInfo();
            copy.Id = Id ?? "";
            copy.Name = Name ?? "";
            copy.Description = Description ?? "";
            copy.DeviceState = DeviceState;
            copy.InstanceId = InstanceId ?? "";
            copy.EnumeratorName = EnumeratorName ?? "";
            copy.HardwareId = HardwareId ?? "";
            copy._selectableLabel = _selectableLabel;
            copy._selectorValue = _selectorValue;
            return copy;
        }
    }

    public static class AudioHelper
    {
        private const string RenderKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render";
        private const string EndpointPrefix = "{0.0.0.00000000}.";

        private static readonly Regex WhitespaceRegex = new Regex(@"\s+", RegexOptions.Compiled);
        private static readonly Regex BtMacRegex = new Regex(@"&([0-9A-Fa-f]{12})(?:_|$|\\)", RegexOptions.Compiled);
        private static readonly Regex GuidRegex = new Regex(@"([0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12})", RegexOptions.Compiled);

        public static bool IsSonarVirtualDevice(AudioDeviceInfo device)
        {
            if (device == null) return false;

            string name = (device.Name ?? "").ToLowerInvariant();
            string desc = (device.Description ?? "").ToLowerInvariant();
            string instId = (device.InstanceId ?? "").ToLowerInvariant();
            string hwId = (device.HardwareId ?? "").ToLowerInvariant();

            return name.Contains("steelseries sonar") ||
                   desc.Contains("steelseries sonar") ||
                   instId.Contains("ven_ssgg") ||
                   hwId.Contains("ven_ssgg");
        }

        public static bool IsHandsFreeDevice(AudioDeviceInfo device)
        {
            if (device == null) return false;

            string name = (device.Name ?? "").ToLowerInvariant();
            string desc = (device.Description ?? "").ToLowerInvariant();
            string enumName = (device.EnumeratorName ?? "").Trim().ToLowerInvariant();
            string instId = (device.InstanceId ?? "").ToLowerInvariant();

            return enumName == "bthhfenum" ||
                   instId.Contains("bthhfenum\\") ||
                   instId.Contains("bthhfpaudio") ||
                   name.Contains("hands-free") ||
                   name.Contains("handsfree") ||
                   name.Contains("hf audio") ||
                   desc.Contains("hands-free") ||
                   desc.Contains("handsfree") ||
                   desc.Contains("hf audio");
        }

        public static List<AudioDeviceInfo> GetAllRenderDevices()
        {
            var list = new List<AudioDeviceInfo>();

            try
            {
                using (RegistryKey baseKey = Registry.LocalMachine.OpenSubKey(RenderKeyPath))
                {
                    if (baseKey == null) return list;

                    string[] subKeys = baseKey.GetSubKeyNames();
                    foreach (string guid in subKeys)
                    {
                        try
                        {
                            using (RegistryKey devKey = baseKey.OpenSubKey(guid))
                            {
                                if (devKey == null) continue;

                                int state = 0;
                                object stVal = devKey.GetValue("DeviceState");
                                if (stVal is int)
                                {
                                    state = (int)stVal;
                                }
                                else if (stVal is uint)
                                {
                                    state = unchecked((int)(uint)stVal);
                                }

                                string name = null;
                                string desc = null;
                                string instanceId = null;
                                string enumeratorName = null;
                                string hardwareId = null;

                                using (RegistryKey propKey = devKey.OpenSubKey("Properties"))
                                {
                                    if (propKey != null)
                                    {
                                        name = ReadRegistryString(propKey, "{a45c254e-df1c-4efd-8020-67d146a850e0},2");
                                        desc = ReadRegistryString(propKey, "{b3f8fa53-0004-438e-9003-51a46e139bfc},6");
                                        instanceId = ReadRegistryString(propKey, "{b3f8fa53-0004-438e-9003-51a46e139bfc},2");
                                        enumeratorName = ReadRegistryString(propKey, "{a45c254e-df1c-4efd-8020-67d146a850e0},24");
                                        hardwareId = ReadRegistryString(propKey, "{a8b865dd-2e3d-4094-ad97-e593a70c75d6},8");
                                    }
                                }

                                if (!string.IsNullOrEmpty(name))
                                {
                                    string endpointId = guid.StartsWith(EndpointPrefix, StringComparison.OrdinalIgnoreCase)
                                        ? guid
                                        : (EndpointPrefix + guid);

                                    list.Add(new AudioDeviceInfo
                                    {
                                        Id = endpointId,
                                        Name = name,
                                        Description = desc ?? "",
                                        DeviceState = state,
                                        InstanceId = instanceId ?? "",
                                        EnumeratorName = enumeratorName ?? "",
                                        HardwareId = hardwareId ?? ""
                                    });
                                }
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }

            return list;
        }

        public static List<AudioDeviceInfo> GetSelectableRenderDevices(bool includeUnplugged)
        {
            return FilterAndDeduplicateDevices(GetAllRenderDevices(), includeUnplugged);
        }

        public static List<AudioDeviceInfo> GetActiveRenderDevices()
        {
            return FilterAndDeduplicateDevices(GetAllRenderDevices(), false);
        }

        public static List<AudioDeviceInfo> FilterAndDeduplicateDevices(IEnumerable<AudioDeviceInfo> rawDevices, bool includeUnplugged)
        {
            var result = new List<AudioDeviceInfo>();
            if (rawDevices == null) return result;

            var filtered = new List<AudioDeviceInfo>();
            foreach (AudioDeviceInfo raw in rawDevices)
            {
                if (raw == null) continue;
                if (string.IsNullOrWhiteSpace(raw.Name)) continue;
                if (IsSonarVirtualDevice(raw)) continue;
                if (IsHandsFreeDevice(raw)) continue;
                if (raw.IsDisabled || raw.IsNotPresent || raw.IsMasked) continue;
                if (!(raw.IsActive || (includeUnplugged && raw.IsUnplugged))) continue;

                filtered.Add(raw.Clone());
            }

            // Step 2: Id deduplication (only collapse entries with identical non-empty Id)
            var byId = new Dictionary<string, AudioDeviceInfo>(StringComparer.OrdinalIgnoreCase);
            var idless = new List<AudioDeviceInfo>();
            foreach (AudioDeviceInfo d in filtered)
            {
                if (string.IsNullOrWhiteSpace(d.Id))
                {
                    idless.Add(d);
                    continue;
                }

                AudioDeviceInfo existing;
                if (byId.TryGetValue(d.Id, out existing))
                {
                    byId[d.Id] = ChoosePreferred(existing, d);
                }
                else
                {
                    byId[d.Id] = d;
                }
            }

            var uniqueById = new List<AudioDeviceInfo>(byId.Values);
            uniqueById.AddRange(idless);

            // Step 3: Physical-identity deduplication
            var btByMac = new Dictionary<string, AudioDeviceInfo>(StringComparer.OrdinalIgnoreCase);
            var nonBtGroups = new Dictionary<string, List<AudioDeviceInfo>>(StringComparer.OrdinalIgnoreCase);

            foreach (AudioDeviceInfo d in uniqueById)
            {
                string mac = ExtractBluetoothMac(d);
                if (!string.IsNullOrEmpty(mac))
                {
                    string btKey = "BT:" + mac;
                    AudioDeviceInfo existing;
                    if (btByMac.TryGetValue(btKey, out existing))
                    {
                        btByMac[btKey] = ChoosePreferred(existing, d);
                    }
                    else
                    {
                        btByMac[btKey] = d;
                    }
                }
                else
                {
                    string normKey = NormalizeForMatch(d.DisplayName);
                    List<AudioDeviceInfo> group;
                    if (!nonBtGroups.TryGetValue(normKey, out group))
                    {
                        group = new List<AudioDeviceInfo>();
                        nonBtGroups[normKey] = group;
                    }
                    group.Add(d);
                }
            }

            var btDisplayNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var survivors = new List<AudioDeviceInfo>(btByMac.Values);
            foreach (AudioDeviceInfo btDev in btByMac.Values)
            {
                btDisplayNames.Add(NormalizeForMatch(btDev.DisplayName));
            }

            foreach (KeyValuePair<string, List<AudioDeviceInfo>> kvp in nonBtGroups)
            {
                List<AudioDeviceInfo> group = kvp.Value;
                bool hasActive = false;
                for (int i = 0; i < group.Count; i++)
                {
                    if (group[i].IsActive)
                    {
                        hasActive = true;
                        break;
                    }
                }

                if (hasActive)
                {
                    // Keep all simultaneous active devices; drop unplugged duplicates of the same DisplayName
                    for (int i = 0; i < group.Count; i++)
                    {
                        if (group[i].IsActive)
                        {
                            survivors.Add(group[i]);
                        }
                    }
                }
                else if (group.Count > 0 && !btDisplayNames.Contains(kvp.Key))
                {
                    AudioDeviceInfo best = group[0];
                    for (int i = 1; i < group.Count; i++)
                    {
                        best = ChoosePreferred(best, group[i]);
                    }
                    survivors.Add(best);
                }
            }

            // Step 4: Deterministic sort (Active first, then normalized DisplayName, then Id)
            survivors.Sort(CompareDevicesDeterministically);

            // Step 5: Labeling & Disambiguation
            var displayCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var distinctEnumsByDisplay = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < survivors.Count; i++)
            {
                AudioDeviceInfo item = survivors[i];
                string normDisplay = NormalizeForMatch(item.DisplayName);

                int count;
                displayCounts.TryGetValue(normDisplay, out count);
                displayCounts[normDisplay] = count + 1;

                HashSet<string> enumSet;
                if (!distinctEnumsByDisplay.TryGetValue(normDisplay, out enumSet))
                {
                    enumSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    distinctEnumsByDisplay[normDisplay] = enumSet;
                }
                enumSet.Add((item.EnumeratorName ?? "").Trim());
            }

            var currentOrdinal = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < survivors.Count; i++)
            {
                AudioDeviceInfo item = survivors[i];
                string normDisplay = NormalizeForMatch(item.DisplayName);
                string cleanDisplay = CollapseSpaces(item.DisplayName);
                int totalForDisplay = displayCounts[normDisplay];

                if (totalForDisplay <= 1)
                {
                    item.SelectableLabel = item.IsUnplugged ? (cleanDisplay + " [Offline]") : cleanDisplay;
                    item.SelectorValue = cleanDisplay;
                }
                else
                {
                    int idx;
                    currentOrdinal.TryGetValue(normDisplay, out idx);
                    idx = idx + 1;
                    currentOrdinal[normDisplay] = idx;

                    HashSet<string> enumSet = distinctEnumsByDisplay[normDisplay];
                    string trimmedEnum = (item.EnumeratorName ?? "").Trim();
                    string disambig;
                    if (enumSet.Count > 1 && !string.IsNullOrEmpty(trimmedEnum))
                    {
                        disambig = string.Format(" [{0} #{1}]", trimmedEnum, idx);
                    }
                    else
                    {
                        disambig = string.Format(" [#{0}]", idx);
                    }

                    item.SelectableLabel = cleanDisplay + disambig + (item.IsUnplugged ? " [Offline]" : "");
                    item.SelectorValue = !string.IsNullOrEmpty(item.Id) ? item.Id : cleanDisplay;
                }

                result.Add(item);
            }

            return result;
        }

        public static AudioDeviceInfo FindMatchingActiveDevice(string keyword)
        {
            return FindMatchingDevice(GetActiveRenderDevices(), keyword);
        }

        public static AudioDeviceInfo FindMatchingDevice(IEnumerable<AudioDeviceInfo> activeDevices, string keyword)
        {
            if (activeDevices == null || string.IsNullOrWhiteSpace(keyword)) return null;

            var candidates = new List<AudioDeviceInfo>();
            foreach (AudioDeviceInfo d in activeDevices)
            {
                if (d == null) continue;
                if (!d.IsActive) continue;
                if (IsSonarVirtualDevice(d) || IsHandsFreeDevice(d)) continue;
                if (d.IsDisabled || d.IsNotPresent || d.IsMasked) continue;
                candidates.Add(d);
            }

            if (candidates.Count == 0) return null;

            candidates.Sort(CompareDevicesDeterministically);

            string kw = keyword.Trim();
            string normKw = NormalizeForMatch(keyword);
            string bareGuid = ExtractGuid(kw);

            // Tier 1: Exact Id or extracted GUID
            for (int i = 0; i < candidates.Count; i++)
            {
                AudioDeviceInfo d = candidates[i];
                if (string.Equals(d.Id, kw, StringComparison.OrdinalIgnoreCase))
                {
                    return d;
                }
                if (!string.IsNullOrEmpty(bareGuid) && !string.IsNullOrEmpty(d.Id))
                {
                    if (string.Equals(d.Id, bareGuid, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(d.Id, "{" + bareGuid + "}", StringComparison.OrdinalIgnoreCase) ||
                        d.Id.EndsWith(".{" + bareGuid + "}", StringComparison.OrdinalIgnoreCase))
                    {
                        return d;
                    }
                }
            }

            if (string.IsNullOrEmpty(normKw)) return null;

            // Tier 2: Exact normalized DisplayName
            for (int i = 0; i < candidates.Count; i++)
            {
                if (NormalizeForMatch(candidates[i].DisplayName) == normKw)
                {
                    return candidates[i];
                }
            }

            // Tier 3a: Exact normalized Description
            for (int i = 0; i < candidates.Count; i++)
            {
                if (!string.IsNullOrEmpty(candidates[i].Description) &&
                    NormalizeForMatch(candidates[i].Description) == normKw)
                {
                    return candidates[i];
                }
            }

            // Tier 3b: Exact normalized Name
            for (int i = 0; i < candidates.Count; i++)
            {
                if (NormalizeForMatch(candidates[i].Name) == normKw)
                {
                    return candidates[i];
                }
            }

            // Tier 4a: Normalized partial substring on Description
            for (int i = 0; i < candidates.Count; i++)
            {
                if (!string.IsNullOrEmpty(candidates[i].Description) &&
                    NormalizeForMatch(candidates[i].Description).Contains(normKw))
                {
                    return candidates[i];
                }
            }

            // Tier 4b: Normalized partial substring on Name
            for (int i = 0; i < candidates.Count; i++)
            {
                if (NormalizeForMatch(candidates[i].Name).Contains(normKw))
                {
                    return candidates[i];
                }
            }

            // Tier 4c: Normalized partial substring on DisplayName
            for (int i = 0; i < candidates.Count; i++)
            {
                if (NormalizeForMatch(candidates[i].DisplayName).Contains(normKw))
                {
                    return candidates[i];
                }
            }

            return null;
        }

        private static string ReadRegistryString(RegistryKey key, string valueName)
        {
            object val = key.GetValue(valueName);
            if (val == null) return null;

            string[] multi = val as string[];
            if (multi != null)
            {
                return string.Join(";", multi);
            }

            return val.ToString();
        }

        private static string CollapseSpaces(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            return WhitespaceRegex.Replace(value.Trim(), " ");
        }

        internal static string NormalizeForMatch(string value)
        {
            return CollapseSpaces(value).ToLowerInvariant();
        }

        private static string ExtractBluetoothMac(AudioDeviceInfo device)
        {
            if (device == null) return null;

            string enumName = (device.EnumeratorName ?? "").Trim();
            string instId = device.InstanceId ?? "";

            bool isBtEnum = string.Equals(enumName, "BTHENUM", StringComparison.OrdinalIgnoreCase) ||
                            instId.IndexOf("BTHENUM\\", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!isBtEnum || string.IsNullOrEmpty(instId)) return null;

            Match m = BtMacRegex.Match(instId);
            if (m.Success)
            {
                return m.Groups[1].Value.ToUpperInvariant();
            }

            return null;
        }

        private static string ExtractGuid(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            Match m = GuidRegex.Match(text);
            if (m.Success)
            {
                return m.Groups[1].Value;
            }
            return null;
        }

        private static AudioDeviceInfo ChoosePreferred(AudioDeviceInfo a, AudioDeviceInfo b)
        {
            if (a == null) return b;
            if (b == null) return a;

            if (a.IsActive != b.IsActive)
            {
                return a.IsActive ? a : b;
            }

            bool aHasDesc = !string.IsNullOrWhiteSpace(a.Description);
            bool bHasDesc = !string.IsNullOrWhiteSpace(b.Description);
            if (aHasDesc != bHasDesc)
            {
                return aHasDesc ? a : b;
            }

            string aInst = a.InstanceId ?? "";
            string bInst = b.InstanceId ?? "";
            bool aVid = aInst.IndexOf("_VID&", StringComparison.OrdinalIgnoreCase) >= 0;
            bool bVid = bInst.IndexOf("_VID&", StringComparison.OrdinalIgnoreCase) >= 0;
            if (aVid != bVid)
            {
                return aVid ? a : b;
            }

            bool aLocal = aInst.IndexOf("_LOCALMFG", StringComparison.OrdinalIgnoreCase) >= 0;
            bool bLocal = bInst.IndexOf("_LOCALMFG", StringComparison.OrdinalIgnoreCase) >= 0;
            if (aLocal != bLocal)
            {
                return aLocal ? b : a;
            }

            bool aHasMeta = !string.IsNullOrWhiteSpace(aInst) || !string.IsNullOrWhiteSpace(a.EnumeratorName);
            bool bHasMeta = !string.IsNullOrWhiteSpace(bInst) || !string.IsNullOrWhiteSpace(b.EnumeratorName);
            if (aHasMeta != bHasMeta)
            {
                return aHasMeta ? a : b;
            }

            int cmp = StringComparer.OrdinalIgnoreCase.Compare(a.Id ?? "", b.Id ?? "");
            return cmp <= 0 ? a : b;
        }

        private static int CompareDevicesDeterministically(AudioDeviceInfo a, AudioDeviceInfo b)
        {
            if (ReferenceEquals(a, b)) return 0;
            if (a == null) return -1;
            if (b == null) return 1;

            if (a.IsActive != b.IsActive)
            {
                return a.IsActive ? -1 : 1;
            }

            int nameCmp = StringComparer.OrdinalIgnoreCase.Compare(
                NormalizeForMatch(a.DisplayName),
                NormalizeForMatch(b.DisplayName));
            if (nameCmp != 0) return nameCmp;

            return StringComparer.OrdinalIgnoreCase.Compare(a.Id ?? "", b.Id ?? "");
        }
    }
}
