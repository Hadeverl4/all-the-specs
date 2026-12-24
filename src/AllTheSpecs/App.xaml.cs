using System.IO;
using System.Windows;
using AllTheSpecs.Services;

namespace AllTheSpecs;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // AllTheSpecs.exe --report <file>: write a text report without opening the window.
        if (e.Args is ["--report", var path])
        {
            int exitCode = 0;
            try { File.WriteAllText(path, Report.Build(html: path.EndsWith(".html", StringComparison.OrdinalIgnoreCase))); }
            catch (Exception ex) { File.WriteAllText(path, ex.ToString()); exitCode = 1; }
            Shutdown(exitCode);
            return;
        }
        new MainWindow().Show();
    }
}
