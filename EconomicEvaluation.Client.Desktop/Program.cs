using Avalonia;
using System;
using System.Threading.Tasks;
using EconomicEvaluation.Client.Services.Logging;

namespace EconomicEvaluation.Client.Desktop
{
    internal sealed class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            ClientLogger.EnsureInitialized();
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                try
                {
                    var ex = e.ExceptionObject as Exception;
                    ClientLogger.Error("app.unhandled_exception", ex, ex?.Message);
                }
                catch
                {
                }
            };
            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                try
                {
                    ClientLogger.Error("app.unobserved_task_exception", e.Exception, e.Exception.Message);
                }
                catch
                {
                }
            };

            BuildAvaloniaApp()
                .StartWithClassicDesktopLifetime(args);
        }

        public static AppBuilder BuildAvaloniaApp()
            => AppBuilder.Configure<App>()
                .UsePlatformDetect()
#if DEBUG
                .WithDeveloperTools()
#endif
                .ConfigureFonts(fontManager => fontManager.AddFontCollection(new EconomicEvaluationFontCollection()))
                .LogToTrace();
    }
}
