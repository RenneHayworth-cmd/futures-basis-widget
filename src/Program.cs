using System;
using System.Threading;
using System.Windows;

namespace BasisWidget
{
    public static class Program
    {
        private const string MutexName = "Global\\FuturesBasisWidget_v1";
        private const string WakeEventName = "Global\\FuturesBasisWidget_Wake_v1";

        [STAThread]
        public static int Main()
        {
            bool createdNew;
            using (Mutex mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    try
                    {
                        using (EventWaitHandle wake = EventWaitHandle.OpenExisting(WakeEventName))
                        {
                            wake.Set();
                        }
                    }
                    catch
                    {
                    }
                    return 0;
                }

                using (EventWaitHandle wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName))
                {
                    Application app = new Application();
                    app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                    MainWindow window = new MainWindow();

                    ThreadPool.RegisterWaitForSingleObject(
                        wakeEvent,
                        delegate
                        {
                            try
                            {
                                window.Dispatcher.BeginInvoke(new Action(window.ActivateFromExternal));
                            }
                            catch
                            {
                            }
                        },
                        null,
                        -1,
                        false);

                    window.Show();
                    return app.Run();
                }
            }
        }
    }
}
