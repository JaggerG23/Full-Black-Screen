using System;
using System.Threading;
using System.Windows.Forms;

namespace MonitorBlackout
{
    internal static class Program
    {
        private const string SingleInstanceMutexName = "Local\\MonitorBlackout_SingleInstance_v1";
        private const string ShowWindowEventName = "Local\\MonitorBlackout_ShowWindow_v1";

        [STAThread]
        private static void Main(string[] args)
        {
            NativeMethods.EnablePerMonitorDpiAwareness();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool startMinimized = false;
            bool startBlackout = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string arg = args[i];
                    if (string.IsNullOrEmpty(arg))
                    {
                        continue;
                    }

                    if (string.Equals(arg, "--minimized", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(arg, "-minimized", StringComparison.OrdinalIgnoreCase))
                    {
                        startMinimized = true;
                    }
                    else if (string.Equals(arg, "--blackout", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(arg, "-blackout", StringComparison.OrdinalIgnoreCase))
                    {
                        startBlackout = true;
                    }
                }
            }

            bool createdNew = false;
            using (Mutex singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out createdNew))
            using (EventWaitHandle showWindowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName))
            {
                if (!createdNew)
                {
                    try
                    {
                        showWindowEvent.Set();
                    }
                    catch
                    {
                    }
                    return;
                }

                using (ManualResetEvent shutdownEvent = new ManualResetEvent(false))
                using (MainForm mainForm = new MainForm(startMinimized, startBlackout))
                {
                    Thread listenerThread = new Thread(delegate()
                    {
                        WaitHandle[] handles = new WaitHandle[] { showWindowEvent, shutdownEvent };
                        while (true)
                        {
                            int signaledIndex = WaitHandle.WaitAny(handles);
                            if (signaledIndex != 0)
                            {
                                break;
                            }

                            try
                            {
                                if (!mainForm.IsDisposed && mainForm.IsHandleCreated)
                                {
                                    mainForm.BeginInvoke(new MethodInvoker(mainForm.ShowFromSingleInstanceSignal));
                                }
                            }
                            catch (ObjectDisposedException)
                            {
                                break;
                            }
                            catch (InvalidOperationException)
                            {
                            }
                        }
                    });
                    listenerThread.IsBackground = true;
                    listenerThread.Name = "MonitorBlackout_ShowWindowListener";
                    listenerThread.Start();

                    try
                    {
                        Application.Run(mainForm);
                    }
                    finally
                    {
                        shutdownEvent.Set();
                        try
                        {
                            listenerThread.Join(1000);
                        }
                        catch
                        {
                        }
                    }
                }

                GC.KeepAlive(singleInstanceMutex);
            }
        }
    }
}
