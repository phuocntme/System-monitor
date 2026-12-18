using TaskbarMonitor.UI;

namespace TaskbarMonitor;

internal static class Program
{
    private const string SingleInstanceMutexName = @"Local\TaskbarMonitor_SingleInstance_v1";

    [STAThread]
    private static void Main()
    {
        using var singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            return;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        using var context = new MonitorApplicationContext();
        Application.Run(context);
    }
}
