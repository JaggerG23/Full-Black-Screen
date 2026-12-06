using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MonitorBlackout
{
    public sealed class MonitorInfoItem
    {
        public int Index { get; set; }
        public string DeviceName { get; set; }
        public string StableId { get; set; }
        public string FriendlyName { get; set; }
        public Rectangle Bounds { get; set; }
        public bool IsPrimary { get; set; }
        public string DisplayLabel { get; set; }

        public MonitorInfoItem()
        {
            DeviceName = string.Empty;
            StableId = string.Empty;
            FriendlyName = string.Empty;
            DisplayLabel = string.Empty;
        }

        public override string ToString()
        {
            if (!string.IsNullOrEmpty(DisplayLabel))
            {
                return DisplayLabel;
            }
            return DeviceName;
        }

        public static List<MonitorInfoItem> EnumerateMonitors()
        {
            List<MonitorInfoItem> items = new List<MonitorInfoItem>();

            NativeMethods.MonitorEnumProc callback = delegate(IntPtr hMonitor, IntPtr hdcMonitor, ref NativeMethods.RECT lprcMonitor, IntPtr dwData)
            {
                NativeMethods.MONITORINFOEX mi = new NativeMethods.MONITORINFOEX();
                mi.cbSize = Marshal.SizeOf(typeof(NativeMethods.MONITORINFOEX));

                if (!NativeMethods.GetMonitorInfo(hMonitor, ref mi))
                {
                    return true;
                }

                Rectangle bounds = Rectangle.FromLTRB(
                    mi.rcMonitor.Left,
                    mi.rcMonitor.Top,
                    mi.rcMonitor.Right,
                    mi.rcMonitor.Bottom);

                if (bounds.Width <= 0 || bounds.Height <= 0)
                {
                    return true;
                }

                string deviceName = mi.szDevice != null ? mi.szDevice.Trim() : string.Empty;
                bool isPrimary = (mi.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0;

                string friendlyName;
                string stableId;
                QueryMonitorIdentity(deviceName, out friendlyName, out stableId);

                MonitorInfoItem item = new MonitorInfoItem();
                item.DeviceName = deviceName;
                item.FriendlyName = friendlyName;
                item.StableId = !string.IsNullOrEmpty(stableId) ? stableId : deviceName;
                item.Bounds = bounds;
                item.IsPrimary = isPrimary;
                items.Add(item);

                return true;
            };

            try
            {
                NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
            }
            catch (Exception)
            {
                items.Clear();
            }

            if (items.Count == 0)
            {
                Screen[] screens = Screen.AllScreens;
                for (int i = 0; i < screens.Length; i++)
                {
                    Screen screen = screens[i];
                    MonitorInfoItem fallback = new MonitorInfoItem();
                    fallback.DeviceName = screen.DeviceName ?? string.Empty;
                    fallback.StableId = fallback.DeviceName;
                    fallback.FriendlyName = "Display";
                    fallback.Bounds = screen.Bounds;
                    fallback.IsPrimary = screen.Primary;
                    items.Add(fallback);
                }
            }

            items.Sort(CompareMonitors);

            for (int i = 0; i < items.Count; i++)
            {
                MonitorInfoItem current = items[i];
                current.Index = i + 1;
                string name = !string.IsNullOrEmpty(current.FriendlyName) ? current.FriendlyName : "Display";
                if (current.IsPrimary)
                {
                    current.DisplayLabel = string.Format(
                        "Display {0} \u2014 {1} ({2}x{3}, Primary)",
                        current.Index,
                        name,
                        current.Bounds.Width,
                        current.Bounds.Height);
                }
                else
                {
                    current.DisplayLabel = string.Format(
                        "Display {0} \u2014 {1} ({2}x{3})",
                        current.Index,
                        name,
                        current.Bounds.Width,
                        current.Bounds.Height);
                }
            }

            return items;
        }

        private static int CompareMonitors(MonitorInfoItem a, MonitorInfoItem b)
        {
            if (a.IsPrimary != b.IsPrimary)
            {
                return a.IsPrimary ? -1 : 1;
            }
            int leftCmp = a.Bounds.Left.CompareTo(b.Bounds.Left);
            if (leftCmp != 0)
            {
                return leftCmp;
            }
            int topCmp = a.Bounds.Top.CompareTo(b.Bounds.Top);
            if (topCmp != 0)
            {
                return topCmp;
            }
            return string.Compare(a.DeviceName, b.DeviceName, StringComparison.OrdinalIgnoreCase);
        }

        private static void QueryMonitorIdentity(string adapterDeviceName, out string friendlyName, out string stableId)
        {
            friendlyName = "Display";
            stableId = string.Empty;

            if (string.IsNullOrEmpty(adapterDeviceName))
            {
                return;
            }

            NativeMethods.DISPLAY_DEVICE chosen = new NativeMethods.DISPLAY_DEVICE();
            bool found = false;

            if (TryFindMonitorDevice(adapterDeviceName, NativeMethods.EDD_GET_DEVICE_INTERFACE_NAME, out chosen))
            {
                found = true;
            }
            else if (TryFindMonitorDevice(adapterDeviceName, 0, out chosen))
            {
                found = true;
            }

            if (found)
            {
                if (!string.IsNullOrEmpty(chosen.DeviceString))
                {
                    string trimmedName = chosen.DeviceString.Trim();
                    if (trimmedName.Length > 0)
                    {
                        friendlyName = trimmedName;
                    }
                }
                if (!string.IsNullOrEmpty(chosen.DeviceID))
                {
                    stableId = chosen.DeviceID.Trim();
                }
            }

            // If EDD_GET_DEVICE_INTERFACE_NAME yielded empty DeviceID, fall back to PnP DeviceID.
            if (string.IsNullOrEmpty(stableId))
            {
                NativeMethods.DISPLAY_DEVICE pnpDevice;
                if (TryFindMonitorDevice(adapterDeviceName, 0, out pnpDevice) && !string.IsNullOrEmpty(pnpDevice.DeviceID))
                {
                    stableId = pnpDevice.DeviceID.Trim();
                }
            }
        }

        private static bool TryFindMonitorDevice(string adapterDeviceName, uint flags, out NativeMethods.DISPLAY_DEVICE result)
        {
            result = new NativeMethods.DISPLAY_DEVICE();
            NativeMethods.DISPLAY_DEVICE first = new NativeMethods.DISPLAY_DEVICE();
            bool hasFirst = false;

            uint devNum = 0;
            while (devNum < 32)
            {
                NativeMethods.DISPLAY_DEVICE dd = new NativeMethods.DISPLAY_DEVICE();
                dd.cb = Marshal.SizeOf(typeof(NativeMethods.DISPLAY_DEVICE));

                if (!NativeMethods.EnumDisplayDevices(adapterDeviceName, devNum, ref dd, flags))
                {
                    break;
                }

                if (!hasFirst)
                {
                    first = dd;
                    hasFirst = true;
                }

                if ((dd.StateFlags & NativeMethods.DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) != 0)
                {
                    result = dd;
                    return true;
                }

                devNum++;
            }

            if (hasFirst)
            {
                result = first;
                return true;
            }

            return false;
        }
    }
}
