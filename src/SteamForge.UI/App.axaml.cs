using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using SteamForge.Core;
using SteamForge.UI.Helpers;
using SteamForge.UI.Views;

namespace SteamForge.UI;

public partial class App : Application
{
    public static AppContainer? Container { get; set; }
    public static IPlatformServices? Platform { get; set; }
    public static Func<MainView, Window>? DesktopWindowFactory { get; set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (Container is null || Platform is null)
            throw new InvalidOperationException("App.Container and App.Platform must be assigned before starting Avalonia.");

        RemoteImage.Configure(Container.HttpClient);
        var state = new AppUiState(Container, Platform);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var mainView = new MainView(state);
            desktop.MainWindow = DesktopWindowFactory is not null
                ? DesktopWindowFactory(mainView)
                : new Window
                {
                    Title = AppInfo.Name,
                    Width = 1160,
                    Height = 760,
                    MinWidth = 440,
                    MinHeight = 600,
                    Content = mainView,
                };
        }
        else if (ApplicationLifetime is IActivityApplicationLifetime activity)
        {
            activity.MainViewFactory = () => new MainView(state);
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime single)
        {
            single.MainView = new MainView(state);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
