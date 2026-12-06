using System;
using Microsoft.Win32;

namespace MonitorBlackout
{
    public static class StartupManager
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "MonitorBlackout";

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null)
                    {
                        return false;
                    }

                    object value = key.GetValue(ValueName);
                    if (value == null)
                    {
                        return false;
                    }

                    return value.ToString().Trim().Length > 0;
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static bool SetEnabled(bool enabled, string exePath, bool startMinimized, out string errorMessage)
        {
            errorMessage = string.Empty;

            try
            {
                if (enabled)
                {
                    if (string.IsNullOrEmpty(exePath) || exePath.Trim().Length == 0)
                    {
                        errorMessage = "Executable path is empty.";
                        return false;
                    }

                    string cleanPath = exePath.Trim().Trim('"');
                    string command = string.Format("\"{0}\"{1}", cleanPath, startMinimized ? " --minimized" : string.Empty);

                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                    {
                        if (key != null)
                        {
                            key.SetValue(ValueName, command, RegistryValueKind.String);
                            return true;
                        }
                    }

                    using (RegistryKey createdKey = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                    {
                        if (createdKey == null)
                        {
                            errorMessage = "Unable to open or create Windows startup registry key.";
                            return false;
                        }

                        createdKey.SetValue(ValueName, command, RegistryValueKind.String);
                        return true;
                    }
                }
                else
                {
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                    {
                        if (key != null && key.GetValue(ValueName) != null)
                        {
                            key.DeleteValue(ValueName, false);
                        }
                    }

                    return true;
                }
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }
        }
    }
}
