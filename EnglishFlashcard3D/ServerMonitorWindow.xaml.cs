using System.Windows;
using EnglishFlashcard3D.ViewModels;

namespace EnglishFlashcard3D;

public partial class ServerMonitorWindow : Window
{
    public ServerMonitorWindow()
    {
        InitializeComponent();
        var viewModel = new ServerMonitorViewModel();
        DataContext = viewModel;
        Closing += (_, _) => viewModel.Dispose();
    }
}
