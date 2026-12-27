using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Reflection;
using System.Runtime.Versioning;

[assembly: AssemblyTitle("DiskBill")]
[assembly: AssemblyDescription("Where did my disk space go?")]
[assembly: AssemblyVersion("0.1.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace DiskBill
{
    public class App : Application
    {
        public static string StorePath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "DiskBill.data"); }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            bool en = args.Contains("--en") || (!args.Contains("--zh") &&
                CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "zh");
            try
            {
                if (args.Length > 0 && args[0] == "--snapshot")
                {
                    if (args.Length > 2) return 2;
                    string root = args.Length > 1 ? args[1] : "C:\\";
                    if (root.Length == 2 && root[1] == ':') root += "\\";
                    var data = Scanner.Scan(root, null, CancellationToken.None);
                    new History(StorePath).Save(data);
                    return 0;
                }
                var app = new App();
                var view = new MainWindow(new History(StorePath), en, args.Contains("--demo"));
                return app.Run(view);
            }
            catch (Exception ex)
            {
                if (args.Length == 0 || args[0] != "--snapshot")
                    MessageBox.Show(ex.Message, "DiskBill", MessageBoxButton.OK, MessageBoxImage.Warning);
                return 1;
            }
        }
    }
}
