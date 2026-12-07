using System.Net.Http;
using System.Windows;
using EnglishFlashcard3D.Services;
using EnglishFlashcard3D.ViewModels;

namespace EnglishFlashcard3D;

public partial class ServerMonitorWindow : Window
{
    public ServerMonitorWindow()
    {
        InitializeComponent();
        var viewModel = new ServerMonitorViewModel();
        DataContext = viewModel;
        Closing += async (_, _) =>
        {
            viewModel.Dispose();
            if (Application.Current is not App app) return;

            app.NotifyServerWindowClosed();
            try
            {
                await new ApiClientService().StopServerAsync();
            }
            catch (HttpRequestException)
            {
            }
            catch (TaskCanceledException)
            {
            }
            finally
            {
                app.ApiServer.Stop();
            }
        };
    }
}
