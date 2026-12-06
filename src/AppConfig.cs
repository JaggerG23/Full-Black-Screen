using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace MonitorBlackout
{
    public sealed class AppConfig
    {
        public bool BlackoutAllMonitors { get; set; }
        public List<string> SelectedMonitorIds { get; set; }
        public bool ScheduleEnabled { get; set; }
        public int TriggerHour { get; set; }
        public int TriggerMinute { get; set; }
        public int DisableHour { get; set; }
        public int DisableMinute { get; set; }
        public bool[] ActiveDays { get; set; }
        public bool HideCursorOnBlackout { get; set; }
        public bool AllowEscapeOrDoubleClickDismiss { get; set; }
        public bool EnableGlobalHotkey { get; set; }
        public bool StartMinimizedToTray { get; set; }
        public bool LaunchAtStartup { get; set; }

        public AppConfig()
        {
            BlackoutAllMonitors = false;
            SelectedMonitorIds = new List<string>();
            ScheduleEnabled = false;
            TriggerHour = 23;
            TriggerMinute = 0;
            DisableHour = 7;
            DisableMinute = 0;
            ActiveDays = new bool[7];
            for (int i = 0; i < 7; i++)
            {
                ActiveDays[i] = true;
            }
            HideCursorOnBlackout = true;
            AllowEscapeOrDoubleClickDismiss = true;
            EnableGlobalHotkey = true;
            StartMinimizedToTray = false;
            LaunchAtStartup = false;
        }

        public static string GetDefaultConfigPath()
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "MonitorBlackout.ini");
        }

        public static AppConfig Load(string path, out bool existed)
        {
            existed = false;
            AppConfig config = new AppConfig();

            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return config;
            }

            string[] lines;
            try
            {
                lines = File.ReadAllLines(path, Encoding.UTF8);
                existed = true;
            }
            catch (Exception)
            {
                return config;
            }

            for (int i = 0; i < lines.Length; i++)
            {
                string rawLine = lines[i];
                if (rawLine == null)
                {
                    continue;
                }

                string line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#") || line.StartsWith("["))
                {
                    continue;
                }

                int eqIndex = line.IndexOf('=');
                if (eqIndex <= 0)
                {
                    continue;
                }

                string key = line.Substring(0, eqIndex).Trim();
                string value = line.Substring(eqIndex + 1).Trim();

                if (string.Equals(key, "BlackoutAllMonitors", StringComparison.OrdinalIgnoreCase))
                {
                    bool parsed;
                    if (TryParseBool(value, out parsed))
                    {
                        config.BlackoutAllMonitors = parsed;
                    }
                }
                else if (string.Equals(key, "MonitorId", StringComparison.OrdinalIgnoreCase) || IsIndexedMonitorKey(key))
                {
                    AddMonitorIdIfMissing(config.SelectedMonitorIds, value);
                }
                else if (string.Equals(key, "SelectedMonitorIds", StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.IsNullOrEmpty(value))
                    {
                        char[] separators = value.IndexOf('|') >= 0
                            ? new char[] { '|' }
                            : new char[] { ';' };
                        string[] parts = value.Split(separators, StringSplitOptions.RemoveEmptyEntries);
                        for (int p = 0; p < parts.Length; p++)
                        {
                            AddMonitorIdIfMissing(config.SelectedMonitorIds, parts[p]);
                        }
                    }
                }
                else if (string.Equals(key, "ScheduleEnabled", StringComparison.OrdinalIgnoreCase))
                {
                    bool parsed;
                    if (TryParseBool(value, out parsed))
                    {
                        config.ScheduleEnabled = parsed;
                    }
                }
                else if (string.Equals(key, "TriggerHour", StringComparison.OrdinalIgnoreCase))
                {
                    int parsed;
                    if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                    {
                        config.TriggerHour = ClampInt(parsed, 0, 23);
                    }
                }
                else if (string.Equals(key, "TriggerMinute", StringComparison.OrdinalIgnoreCase))
                {
                    int parsed;
                    if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                    {
                        config.TriggerMinute = ClampInt(parsed, 0, 59);
                    }
                }
                else if (string.Equals(key, "DisableHour", StringComparison.OrdinalIgnoreCase))
                {
                    int parsed;
                    if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                    {
                        config.DisableHour = ClampInt(parsed, 0, 23);
                    }
                }
                else if (string.Equals(key, "DisableMinute", StringComparison.OrdinalIgnoreCase))
                {
                    int parsed;
                    if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                    {
                        config.DisableMinute = ClampInt(parsed, 0, 59);
                    }
                }
                else if (string.Equals(key, "ActiveDays", StringComparison.OrdinalIgnoreCase))
                {
                    ParseActiveDays(value, config.ActiveDays);
                }
                else if (string.Equals(key, "HideCursorOnBlackout", StringComparison.OrdinalIgnoreCase))
                {
                    bool parsed;
                    if (TryParseBool(value, out parsed))
                    {
                        config.HideCursorOnBlackout = parsed;
                    }
                }
                else if (string.Equals(key, "AllowEscapeOrDoubleClickDismiss", StringComparison.OrdinalIgnoreCase))
                {
                    bool parsed;
                    if (TryParseBool(value, out parsed))
                    {
                        config.AllowEscapeOrDoubleClickDismiss = parsed;
                    }
                }
                else if (string.Equals(key, "EnableGlobalHotkey", StringComparison.OrdinalIgnoreCase))
                {
                    bool parsed;
                    if (TryParseBool(value, out parsed))
                    {
                        config.EnableGlobalHotkey = parsed;
                    }
                }
                else if (string.Equals(key, "StartMinimizedToTray", StringComparison.OrdinalIgnoreCase))
                {
                    bool parsed;
                    if (TryParseBool(value, out parsed))
                    {
                        config.StartMinimizedToTray = parsed;
                    }
                }
                else if (string.Equals(key, "LaunchAtStartup", StringComparison.OrdinalIgnoreCase))
                {
                    bool parsed;
                    if (TryParseBool(value, out parsed))
                    {
                        config.LaunchAtStartup = parsed;
                    }
                }
            }

            return config;
        }

        public void Save(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                throw new ArgumentException("Configuration file path cannot be empty.", "path");
            }

            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            int triggerHour = ClampInt(TriggerHour, 0, 23);
            int triggerMinute = ClampInt(TriggerMinute, 0, 59);
            int disableHour = ClampInt(DisableHour, 0, 23);
            int disableMinute = ClampInt(DisableMinute, 0, 59);

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("; MonitorBlackout portable configuration");
            sb.AppendLine("[Monitors]");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "BlackoutAllMonitors={0}", BlackoutAllMonitors ? "true" : "false"));

            if (SelectedMonitorIds != null)
            {
                for (int i = 0; i < SelectedMonitorIds.Count; i++)
                {
                    string id = SelectedMonitorIds[i];
                    if (string.IsNullOrEmpty(id))
                    {
                        continue;
                    }

                    string sanitized = id.Replace("\r", string.Empty).Replace("\n", string.Empty).Trim();
                    if (sanitized.Length > 0)
                    {
                        sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "MonitorId={0}", sanitized));
                    }
                }
            }

            sb.AppendLine();
            sb.AppendLine("[Schedule]");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "ScheduleEnabled={0}", ScheduleEnabled ? "true" : "false"));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "TriggerHour={0}", triggerHour));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "TriggerMinute={0}", triggerMinute));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "DisableHour={0}", disableHour));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "DisableMinute={0}", disableMinute));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "ActiveDays={0}", FormatActiveDays(ActiveDays)));

            sb.AppendLine();
            sb.AppendLine("[Behavior]");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "HideCursorOnBlackout={0}", HideCursorOnBlackout ? "true" : "false"));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "AllowEscapeOrDoubleClickDismiss={0}", AllowEscapeOrDoubleClickDismiss ? "true" : "false"));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "EnableGlobalHotkey={0}", EnableGlobalHotkey ? "true" : "false"));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "StartMinimizedToTray={0}", StartMinimizedToTray ? "true" : "false"));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "LaunchAtStartup={0}", LaunchAtStartup ? "true" : "false"));

            string tempPath = path + ".tmp." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(tempPath, sb.ToString(), new UTF8Encoding(false));

                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(tempPath, path, null);
                    }
                    catch (IOException)
                    {
                        File.Delete(path);
                        File.Move(tempPath, path);
                    }
                    catch (PlatformNotSupportedException)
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
            finally
            {
                if (File.Exists(tempPath))
                {
                    try
                    {
                        File.Delete(tempPath);
                    }
                    catch (Exception)
                    {
                    }
                }
            }
        }

        public bool IsMonitorIdSelected(string stableId, string deviceName)
        {
            if (SelectedMonitorIds == null || SelectedMonitorIds.Count == 0)
            {
                return false;
            }

            bool hasStable = !string.IsNullOrEmpty(stableId);
            bool hasDevice = !string.IsNullOrEmpty(deviceName);

            for (int i = 0; i < SelectedMonitorIds.Count; i++)
            {
                string entry = SelectedMonitorIds[i];
                if (string.IsNullOrEmpty(entry))
                {
                    continue;
                }

                if (hasStable && string.Equals(entry, stableId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                if (hasDevice && string.Equals(entry, deviceName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsIndexedMonitorKey(string key)
        {
            if (key.Length <= 9 || !key.StartsWith("MonitorId", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            for (int i = 9; i < key.Length; i++)
            {
                if (!char.IsDigit(key[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private static void AddMonitorIdIfMissing(List<string> list, string rawId)
        {
            if (list == null || string.IsNullOrEmpty(rawId))
            {
                return;
            }

            string trimmed = rawId.Trim();
            if (trimmed.Length == 0)
            {
                return;
            }

            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            list.Add(trimmed);
        }

        private static bool TryParseBool(string value, out bool result)
        {
            result = false;
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            string trimmed = value.Trim();
            if (string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "1", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "yes", StringComparison.OrdinalIgnoreCase))
            {
                result = true;
                return true;
            }

            if (string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "0", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "no", StringComparison.OrdinalIgnoreCase))
            {
                result = false;
                return true;
            }

            return false;
        }

        private static int ClampInt(int value, int min, int max)
        {
            if (value < min)
            {
                return min;
            }

            if (value > max)
            {
                return max;
            }

            return value;
        }

        private static void ParseActiveDays(string value, bool[] activeDays)
        {
            if (string.IsNullOrEmpty(value) || activeDays == null || activeDays.Length < 7)
            {
                return;
            }

            string trimmed = value.Trim();
            if (trimmed.Length == 7 && trimmed.IndexOf(',') < 0 && trimmed.IndexOf(';') < 0)
            {
                bool allBinary = true;
                for (int i = 0; i < 7; i++)
                {
                    if (trimmed[i] != '0' && trimmed[i] != '1')
                    {
                        allBinary = false;
                        break;
                    }
                }

                if (allBinary)
                {
                    for (int i = 0; i < 7; i++)
                    {
                        activeDays[i] = trimmed[i] == '1';
                    }
                    return;
                }
            }

            string[] tokens = trimmed.Split(new char[] { ',', ';' }, StringSplitOptions.None);
            if (tokens.Length == 7)
            {
                for (int i = 0; i < 7; i++)
                {
                    bool parsed;
                    if (TryParseBool(tokens[i], out parsed))
                    {
                        activeDays[i] = parsed;
                    }
                }
                return;
            }

            string[] dayNames = new string[] { "sun", "mon", "tue", "wed", "thu", "fri", "sat" };
            bool matchedAnyDayName = false;
            bool[] parsedDays = new bool[7];

            for (int i = 0; i < tokens.Length; i++)
            {
                string token = tokens[i].Trim().ToLowerInvariant();
                for (int d = 0; d < 7; d++)
                {
                    if (token == dayNames[d] || token.StartsWith(dayNames[d], StringComparison.Ordinal))
                    {
                        parsedDays[d] = true;
                        matchedAnyDayName = true;
                        break;
                    }
                }
            }

            if (matchedAnyDayName)
            {
                for (int d = 0; d < 7; d++)
                {
                    activeDays[d] = parsedDays[d];
                }
            }
        }

        private static string FormatActiveDays(bool[] activeDays)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < 7; i++)
            {
                if (i > 0)
                {
                    sb.Append(',');
                }

                bool enabled = activeDays != null && i < activeDays.Length ? activeDays[i] : true;
                sb.Append(enabled ? '1' : '0');
            }

            return sb.ToString();
        }
    }
}
