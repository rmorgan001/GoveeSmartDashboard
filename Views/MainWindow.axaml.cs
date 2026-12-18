using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using GoVeeSmartDashboard.ViewModels;

namespace GoVeeSmartDashboard.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Closing += (_, _) =>
        {
            if (WindowState == WindowState.Normal && DataContext is MainWindowViewModel vm)
                vm.SaveWindowSize(ClientSize.Width, ClientSize.Height);
        };
        Closed += (_,_) => (DataContext as MainWindowViewModel)?.Dispose();
    }
    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
