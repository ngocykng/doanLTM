using System.Windows;
using EnglishFlashcard3D.Services;

namespace EnglishFlashcard3D;

public partial class App : Application
{
    public ApiServerProcessManager ApiServer { get; } = new();
    public event EventHandler? ServerWindowClosed;

    public void NotifyServerWindowClosed() => ServerWindowClosed?.Invoke(this, EventArgs.Empty);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ApiServer.Start();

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

