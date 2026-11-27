using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace Playout;

public partial class App : System.Windows.Application
{
    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Un canal 24/7 no puede dormir el equipo.
        SetThreadExecutionState(EsContinuous | EsSystemRequired);
        Audit("INICIO");
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            Log("Error en la interfaz", args.Exception);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            args.SetObserved();
            Log("Error en segundo plano", args.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Log("Error grave", args.ExceptionObject as Exception);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Audit("PROCESS EXIT");
        AppDomain.CurrentDomain.FirstChanceException += (_, args) =>
        {
            if (args.Exception is InvalidOperationException error &&
                error.Message.Contains("calling thread", StringComparison.OrdinalIgnoreCase))
            {
                Log("Hilo cruzado (primera oportunidad)", error);
            }
        };
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SetThreadExecutionState(EsContinuous);
        Audit("CIERRE");
        base.OnExit(e);
    }

    private static string Folder()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Playout");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void Audit(string what)
    {
        try
        {
            File.AppendAllText(
                Path.Combine(Folder(), "app.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {what}{Environment.NewLine}");
        }
        catch (Exception)
        {
        }
    }

    private static void Log(string title, Exception? ex)
    {
        try
        {
            File.AppendAllText(
                Path.Combine(Folder(), "errores.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {title}: {ex}{Environment.NewLine}");
        }
        catch (Exception)
        {
        }
    }
}
