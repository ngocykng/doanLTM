using System.Windows;

namespace EnglishFlashcard3D;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var serverWindow = new ServerMonitorWindow();
        var clientWindow = new MainWindow();
        MainWindow = clientWindow;

        var workArea = SystemParameters.WorkArea;
        serverWindow.Left = workArea.Left + 12;
        serverWindow.Top = workArea.Top + 12;
        clientWindow.Left = Math.Max(workArea.Left, workArea.Right - clientWindow.Width - 12);
        clientWindow.Top = workArea.Top + 12;

        serverWindow.Show();
        clientWindow.Show();
    }
}

