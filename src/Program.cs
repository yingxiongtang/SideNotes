using System;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

[assembly: AssemblyTitle("侧签")]
[assembly: AssemblyDescription("Windows 命令与文本侧栏")]
[assembly: AssemblyProduct("侧签")]
[assembly: AssemblyVersion("1.2.0.0")]
[assembly: AssemblyFileVersion("1.2.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace SideNotes
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            try
            {
                AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges", false);
                // The static panels do not need a resident Direct3D device.
                RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
                string dataDirectory = Environment.GetEnvironmentVariable("SIDENOTES_DATA_DIR");
                if (string.IsNullOrWhiteSpace(dataDirectory))
                    dataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SideNotes");
                dataDirectory = Path.GetFullPath(dataDirectory);
                string instanceName = InstanceName(dataDirectory);

                bool firstInstance;
                using (Mutex instance = new Mutex(true, instanceName, out firstInstance))
                using (EventWaitHandle revealSignal = new EventWaitHandle(false, EventResetMode.AutoReset, instanceName + "-reveal"))
                {
                    if (!firstInstance)
                    {
                        revealSignal.Set();
                        return;
                    }

                    try { Run(dataDirectory, revealSignal); }
                    finally { instance.ReleaseMutex(); }
                }
            }
            catch (Exception exception)
            {
                string cause = exception.GetBaseException().Message;
                string detail = exception.Message == cause ? cause : exception.Message + "\n" + cause;
                MessageBox.Show("无法启动侧签。\n\n" + detail, "侧签", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static void Run(string dataDirectory, EventWaitHandle revealSignal)
        {
            Application app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources.MergedDictionaries.Add(LoadXaml<ResourceDictionary>("Theme.xaml"));
            LibraryStore store = new LibraryStore(dataDirectory);
            bool recovered;
            Library library = store.Load(out recovered);
            Panel panel = new Panel(store, library);

            using (DockedApp windows = new DockedApp(app, panel, recovered))
            {
                RegisteredWaitHandle listener = ThreadPool.RegisterWaitForSingleObject(revealSignal, delegate
                {
                    app.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(windows.OpenOnPointerScreen));
                }, null, Timeout.Infinite, false);

                try
                {
                    windows.OpenOnPointerScreen();
                    app.Run();
                }
                finally { listener.Unregister(null); }
            }
        }

        private static string InstanceName(string dataDirectory)
        {
            string canonicalDirectory = dataDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToUpperInvariant();
            using (SHA256 hash = SHA256.Create())
            {
                byte[] identifier = hash.ComputeHash(Encoding.Unicode.GetBytes(canonicalDirectory));
                return @"Local\SideNotes-" + BitConverter.ToString(identifier, 0, 16).Replace("-", "");
            }
        }

        internal static T LoadXaml<T>(string file) where T : class
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SideNotes." + file))
                return (T)XamlReader.Load(stream);
        }
    }
}
