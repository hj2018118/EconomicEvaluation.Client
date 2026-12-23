using Avalonia;
using Avalonia.Browser;
using Avalonia.Media;
using Avalonia.Skia;
using EconomicEvaluation.Client;
using EconomicEvaluation.Client.Configuration;
using EconomicEvaluation.Client.Services.Logging;
using System;
using System.Linq;
using System.Text;
using System.Runtime.Versioning;
using System.Threading.Tasks;

internal sealed partial class Program
{
    private static Task Main(string[] args)
    {
        var configBase64 = args.FirstOrDefault(x => x.StartsWith("--configBase64=", StringComparison.Ordinal));
        if (!string.IsNullOrWhiteSpace(configBase64))
        {
            var base64 = configBase64["--configBase64=".Length..];
            try
            {
                var xml = Encoding.UTF8.GetString(Convert.FromBase64String(base64));
                ConfigManager.SetSettingsXml(xml);
            }
            catch
            {
            }
        }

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

        return BuildAvaloniaApp()
            .With(new FontManagerOptions
            {
                DefaultFamilyName = "fonts:EconomicEvaluation#Alibaba PuHuiTi 3.0 55 Regular, fonts:EconomicEvaluation#Noto Color Emoji"
            })
            .With(new SkiaOptions())
#if DEBUG
            .WithDeveloperTools()
#endif
            .StartBrowserAppAsync("out");
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UseSkia()
            .ConfigureFonts(fontManager => fontManager.AddFontCollection(new EconomicEvaluationFontCollection()));
}
