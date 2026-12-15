using System.Collections.ObjectModel;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows.Input;
using EnglishFlashcard3D.Models;
using EnglishFlashcard3D.Services;

namespace EnglishFlashcard3D.ViewModels;

public sealed class ServerMonitorViewModel : BaseViewModel, IDisposable
{
    private readonly TcpMonitorClient _tcpClient = new();
    private readonly CancellationTokenSource _stopMonitoring = new();
    private readonly List<MySqlLogItem> _allMySqlLogs = new();

    private string _serverStatus = "Đang kết nối...";
    private string _connectionMessage = "Đang chờ gói tin TCP từ server.";
    private string _lastUpdated = "";
    private string _serverBindAddress = "Chưa kết nối";
    private ErrorLogItem? _selectedErrorLog;
    private MySqlLogItem? _selectedMySqlLog;
    private string _selectedMySqlFilter = "Tất cả";
    private string _tcpTabHeader = "Kết nối TCP (0)";
    private string _errorTabHeader = "Bắt lỗi (0)";
    private string _mysqlTabHeader = "MySQL (0)";

    public ServerMonitorViewModel()
    {
        SocketAddress = _tcpClient.Address;
        LocalIpv4Addresses = GetLocalIpv4Addresses();
        ClearErrorsCommand = new RelayCommand(_ => _ = ClearTargetAsync("errors"));
        ClearMySqlLogsCommand = new RelayCommand(_ => _ = ClearTargetAsync("mysql"));
        _ = MonitorServerAsync(_stopMonitoring.Token);
    }

    public ObservableCollection<ApiLogItem> Logs { get; } = new();
    public ObservableCollection<ErrorLogItem> ErrorLogs { get; } = new();
    public ObservableCollection<MySqlLogItem> FilteredMySqlLogs { get; } = new();

    public IReadOnlyList<string> MySqlFilterOptions { get; } = new[]
    {
        "Tất cả", "SELECT", "INSERT", "UPDATE", "DELETE", "DDL"
    };

    public ICommand ClearErrorsCommand { get; }
    public ICommand ClearMySqlLogsCommand { get; }

    public string SocketAddress { get; }
    public string ServerBindAddress { get => _serverBindAddress; private set => SetField(ref _serverBindAddress, value); }
    public string LocalIpv4Addresses { get; }
    public string ServerStatus { get => _serverStatus; private set => SetField(ref _serverStatus, value); }
    public string ConnectionMessage { get => _connectionMessage; private set => SetField(ref _connectionMessage, value); }
    public string LastUpdated { get => _lastUpdated; private set => SetField(ref _lastUpdated, value); }

    public string TcpTabHeader { get => _tcpTabHeader; private set => SetField(ref _tcpTabHeader, value); }
    public string ErrorTabHeader { get => _errorTabHeader; private set => SetField(ref _errorTabHeader, value); }
    public string MySqlTabHeader { get => _mysqlTabHeader; private set => SetField(ref _mysqlTabHeader, value); }

    public ErrorLogItem? SelectedErrorLog
    {
        get => _selectedErrorLog;
        set
        {
            if (SetField(ref _selectedErrorLog, value))
                OnPropertyChanged(nameof(SelectedErrorDetailText));
        }
    }

    public MySqlLogItem? SelectedMySqlLog
    {
        get => _selectedMySqlLog;
        set
        {
            if (SetField(ref _selectedMySqlLog, value))
                OnPropertyChanged(nameof(SelectedMySqlDetailText));
        }
    }

    public string SelectedMySqlFilter
    {
        get => _selectedMySqlFilter;
        set
        {
            if (SetField(ref _selectedMySqlFilter, value))
                ApplyMySqlFilter();
        }
    }

    public string SelectedErrorDetailText
    {
        get
        {
            if (SelectedErrorLog is null)
                return "Chọn một dòng lỗi ở bảng trên để xem chi tiết thông báo, tính năng phát sinh và stack trace.";

            var sb = new StringBuilder();
            sb.AppendLine($"[{SelectedErrorLog.DisplayTimestamp}] [{SelectedErrorLog.Source}] {SelectedErrorLog.Error_Type}");
            sb.AppendLine($"Tính năng: {SelectedErrorLog.Feature}");
            if (!string.IsNullOrWhiteSpace(SelectedErrorLog.User_Email))
                sb.AppendLine($"Tài khoản: {SelectedErrorLog.User_Email}");
            if (!string.IsNullOrWhiteSpace(SelectedErrorLog.Client_Ip))
                sb.AppendLine($"Client IP: {SelectedErrorLog.Client_Ip}");
            sb.AppendLine($"Lỗi: {SelectedErrorLog.Message}");
            if (!string.IsNullOrWhiteSpace(SelectedErrorLog.Detail))
            {
                sb.AppendLine("--- Chi tiết ---");
                sb.Append(SelectedErrorLog.Detail);
            }
            return sb.ToString();
        }
    }

    public string SelectedMySqlDetailText
    {
        get
        {
            if (SelectedMySqlLog is null)
                return "Chọn một dòng lệnh MySQL ở bảng trên để xem đầy đủ câu SQL và tham số.";

            var sb = new StringBuilder();
            sb.AppendLine($"[{SelectedMySqlLog.DisplayTimestamp}] {SelectedMySqlLog.Command_Type} | Bảng: {SelectedMySqlLog.Table_Name} | Tính năng: {SelectedMySqlLog.Feature} | {SelectedMySqlLog.Rows_Affected} dòng | {SelectedMySqlLog.Duration_Ms} ms | {SelectedMySqlLog.Status}");
            sb.AppendLine(SelectedMySqlLog.Sql_Command);
            if (!string.IsNullOrWhiteSpace(SelectedMySqlLog.Error_Message))
            {
                sb.AppendLine("--- Lỗi MySQL ---");
                sb.Append(SelectedMySqlLog.Error_Message);
            }
            return sb.ToString();
        }
    }

    public void Dispose()
    {
        _stopMonitoring.Cancel();
        _stopMonitoring.Dispose();
    }

    private async Task ClearTargetAsync(string target)
    {
        try
        {
            await _tcpClient.ClearMonitorLogsAsync(target, _stopMonitoring.Token);
            if (target == "errors")
            {
                ErrorLogs.Clear();
                SelectedErrorLog = null;
                ErrorTabHeader = "Bắt lỗi (0)";
            }
            else if (target == "mysql")
            {
                _allMySqlLogs.Clear();
                FilteredMySqlLogs.Clear();
                SelectedMySqlLog = null;
                MySqlTabHeader = "MySQL (0)";
            }
        }
        catch
        {
        }
    }

    private async Task MonitorServerAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var snapshot = await _tcpClient.GetSnapshotAsync(cancellationToken);

                var tcpLogs = snapshot.Logs
                    .Where(log => !string.Equals(log.Endpoint, "monitor.snapshot", StringComparison.Ordinal))
                    .ToList();
                SyncCollection(Logs, tcpLogs, item => item.Id);
                TcpTabHeader = $"Kết nối TCP ({Logs.Count})";

                var selectedErrorId = SelectedErrorLog?.Id;
                SyncCollection(ErrorLogs, snapshot.ErrorLogs, item => item.Id);
                ErrorTabHeader = $"Bắt lỗi ({ErrorLogs.Count})";
                if (selectedErrorId is not null)
                    SelectedErrorLog = ErrorLogs.FirstOrDefault(x => x.Id == selectedErrorId);
                else if (SelectedErrorLog is null && ErrorLogs.Count > 0)
                    SelectedErrorLog = ErrorLogs[0];

                var hasMySqlChanged = _allMySqlLogs.Count != snapshot.MySqlLogs.Count
                    || (_allMySqlLogs.Count > 0 && snapshot.MySqlLogs.Count > 0 && _allMySqlLogs[0].Id != snapshot.MySqlLogs[0].Id);
                if (hasMySqlChanged)
                {
                    _allMySqlLogs.Clear();
                    _allMySqlLogs.AddRange(snapshot.MySqlLogs);
                    ApplyMySqlFilter();
                }
                MySqlTabHeader = $"MySQL ({_allMySqlLogs.Count})";

                ServerBindAddress = $"{snapshot.ServerAddress}:{snapshot.Port}";
                ServerStatus = "ĐANG LẮNG NGHE TCP";
                ConnectionMessage = "Đã gửi gói monitor.snapshot và nhận log TCP, lỗi & MySQL từ server.";
                LastUpdated = DateTime.Now.ToString("HH:mm:ss.fff");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (OperationCanceledException)
            {
                ServerStatus = "NGẮT KẾT NỐI";
                ConnectionMessage = "Kết nối TCP hết thời gian; đang thử lại...";
            }
            catch (SocketException)
            {
                ServerStatus = "NGẮT KẾT NỐI";
                ConnectionMessage = "Không kết nối được socket TCP; đang thử lại...";
            }
            catch (IOException)
            {
                ServerStatus = "LỖI GÓI TIN";
                ConnectionMessage = "Server đóng kết nối hoặc trả gói tin không hợp lệ; đang thử lại...";
            }
            catch (JsonException)
            {
                ServerStatus = "LỖI DỮ LIỆU";
                ConnectionMessage = "Không giải mã được phản hồi JSON trong gói TCP; đang thử lại...";
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    private void ApplyMySqlFilter()
    {
        var selectedId = SelectedMySqlLog?.Id;
        var filtered = SelectedMySqlFilter == "Tất cả"
            ? _allMySqlLogs
            : _allMySqlLogs.Where(item => string.Equals(item.Command_Type, SelectedMySqlFilter, StringComparison.OrdinalIgnoreCase)).ToList();

        FilteredMySqlLogs.Clear();
        foreach (var item in filtered)
            FilteredMySqlLogs.Add(item);

        if (selectedId is not null)
            SelectedMySqlLog = FilteredMySqlLogs.FirstOrDefault(x => x.Id == selectedId);
        else if (FilteredMySqlLogs.Count > 0)
            SelectedMySqlLog = FilteredMySqlLogs[0];
        else
            SelectedMySqlLog = null;
    }

    private static void SyncCollection<T>(ObservableCollection<T> target, IReadOnlyList<T> incoming, Func<T, string> keySelector)
    {
        if (target.Count == incoming.Count && (target.Count == 0 || keySelector(target[0]) == keySelector(incoming[0])))
            return;

        target.Clear();
        foreach (var item in incoming)
            target.Add(item);
    }

    private static string GetLocalIpv4Addresses()
    {
        try
        {
            var addresses = Dns.GetHostAddresses(Dns.GetHostName())
                .Where(address => address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address))
                .Select(address => address.ToString())
                .Distinct()
                .ToArray();
            return addresses.Length == 0 ? "Không tìm thấy IPv4 nội bộ" : string.Join(", ", addresses);
        }
        catch (SocketException)
        {
            return "Không xác định được IPv4 nội bộ";
        }
    }
}
