using System;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace PinkKitty
{
    internal static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // one kitty at a time: a second launch (e.g. clicking the pinned taskbar icon) just opens the panel
            using var mutex = new Mutex(true, "PinkKitty.DesktopPet.SingleInstance", out bool first);
            if (!first)
            {
                try { using var ev = EventWaitHandle.OpenExisting("PinkKitty.DesktopPet.ShowPanel"); ev.Set(); } catch { }
                return;
            }
            using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "PinkKitty.DesktopPet.ShowPanel");

            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => Log.Error(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => { if (e.ExceptionObject is Exception ex) Log.Error(ex); };

            bool startHidden = args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
            var app = new App(startHidden);

            var listener = new Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        showEvent.WaitOne();
                        if (app.Exiting) return;
                        app.Panel.BeginInvoke(new Action(app.ShowPanel));
                    }
                    catch { return; }
                }
            }) { IsBackground = true, Name = "ShowPanelListener" };
            listener.Start();

            Application.Run(app);
        }
    }
}
