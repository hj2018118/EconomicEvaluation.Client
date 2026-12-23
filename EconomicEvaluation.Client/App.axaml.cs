using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Documents;
using Avalonia.Data.Core;
using Avalonia.Data.Core.Plugins;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using EconomicEvaluation.Client.Configuration;
using EconomicEvaluation.Client.Services;
using EconomicEvaluation.Client.ViewModels;
using EconomicEvaluation.Client.Views;
using System.Linq;
using System;

namespace EconomicEvaluation.Client
{
    public partial class App : Application
    {
        public override void Initialize()
        {
            if (OperatingSystem.IsBrowser())
            {
                var fontFamily = new FontFamily("fonts:EconomicEvaluation#Alibaba PuHuiTi 3.0 55 Regular, fonts:EconomicEvaluation#Noto Color Emoji");
                DataTemplates.Add(new ViewLocator());
                Styles.Add(new FluentTheme());
                Styles.Add(new Style(x => x.OfType<Control>())
                {
                    Setters =
                    {
                        new Setter(TextElement.FontFamilyProperty, fontFamily)
                    }
                });
                Styles.Add(new Style(x => x.OfType<TextBlock>())
                {
                    Setters =
                    {
                        new Setter(TextBlock.FontFamilyProperty, fontFamily)
                    }
                });
                Styles.Add(new Style(x => x.OfType<TextBox>())
                {
                    Setters =
                    {
                        new Setter(TextBox.FontFamilyProperty, fontFamily)
                    }
                });
                return;
            }
            AvaloniaXamlLoader.Load(this);
        }

        // 重写框架初始化完成方法，这是Avalonia应用启动后的核心初始化逻辑入口
        public override void OnFrameworkInitializationCompleted()
        {
            // 社区版无需登录；其他版本通过主界面"账户"菜单登录。所有版本启动后直接进入主界面
            var isCommunityOffline =
                EditionFeatures.ParseOrDefault(ConfigManager.Settings.Edition) == ProductEdition.Community;
            if (isCommunityOffline)
                EditionFeatureService.SetFromLogin(ProductEdition.Community);

            // 判断当前应用生命周期是否为经典桌面端生命周期（支持Windows/macOS/Linux桌面平台）
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                // 直接以主功能窗口启动，登录入口位于主界面"账户"菜单
                var mainWindow = new MathWindow();
                desktop.MainWindow = mainWindow;
                mainWindow.Show();
            }
            // 否则判断是否为单视图应用生命周期（通常用于浏览器、手机等单页面应用平台）
            else if (ApplicationLifetime is ISingleViewApplicationLifetime singleViewPlatform)
            {
                ChatLlmSettingsStore.Current = new BrowserChatLlmSettingsStore();
                // 直接以主功能视图启动，登录入口位于"账户"菜单
                var first = new MathView { DataContext = new MathViewModel() };
                ApplyWebFontWeightFix(first);
                singleViewPlatform.MainView = first;
            }

            // 调用基类的框架初始化完成方法，完成基类的后续逻辑处理
            base.OnFrameworkInitializationCompleted();
        }

        internal static void ApplyWebFontWeightFix(Control root)
        {
            if (!OperatingSystem.IsBrowser())
                return;

            NormalizeFontWeights(root);
            root.AttachedToVisualTree += (_, _) => NormalizeFontWeights(root);
        }

        private static void NormalizeFontWeights(ILogical root)
        {
            if (root is AvaloniaObject obj)
                obj.SetValue(TextElement.FontWeightProperty, FontWeight.Normal);

            foreach (var child in root.LogicalChildren)
                NormalizeFontWeights(child);
        }
    }
}
