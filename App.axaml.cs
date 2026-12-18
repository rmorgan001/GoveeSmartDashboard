using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using GoVeeSmartDashboard.Services;
using GoVeeSmartDashboard.ViewModels;
using GoVeeSmartDashboard.Views;

namespace GoVeeSmartDashboard;

public class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settings = new SettingsService();
            var window = new MainWindow
            {
                DataContext = new MainWindowViewModel(settings, new GoVeeApiClient(), new GoVeeBleService(), new LoggingService())
            };
            // Restore the last window size (small file, so a quick synchronous read off the UI thread is fine).
            var saved = Task.Run(settings.LoadAsync).GetAwaiter().GetResult();
            if (saved.WindowWidth >= 400 && saved.WindowHeight >= 300)
            {
                window.Width = saved.WindowWidth;
                window.Height = saved.WindowHeight;
            }
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
