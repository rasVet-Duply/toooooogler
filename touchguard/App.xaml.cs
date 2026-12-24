using System.Threading;
using System.Windows;

namespace TouchGuard
{
    public partial class App : Application
    {
        Mutex mutex;
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            mutex = new Mutex(true, "TouchGuard.Single", out bool first);
            if (!first) { MessageBox.Show("TouchGuard is already running. Check the tray."); Shutdown(); return; }
            new MainWindow().Show();
        }
    }
}
