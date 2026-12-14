using System.Collections.ObjectModel;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using EnglishFlashcard3D.Models;
using EnglishFlashcard3D.Services;

namespace EnglishFlashcard3D.ViewModels;

public sealed class ServerMonitorViewModel : BaseViewModel, IDisposable
{
    private readonly TcpMonitorClient _tcpClient = new();
    private readonly CancellationTokenSource _stopMonitoring = new();
    private string _serverStatus = "Đang kết nối...";
    private string _connectionMessage = "Đang chờ gói tin TCP từ server.";
    private string _lastUpdated = "";
    private string _serverBindAddress = "Chưa kết nối";

    public ServerMonitorViewModel()
    {
        SocketAddress = _tcpClient.Address;
        LocalIpv4Addresses = GetLocalIpv4Addresses();
        _ = MonitorServerAsync(_stopMonitoring.Token);
    }

    public ObservableCollection<ApiLogItem> Logs { get; } = new();
    public string SocketAddress { get; }
    public string ServerBindAddress { get => _serverBindAddress; private set => SetField(ref _serverBindAddress, value); }
    public string LocalIpv4Addresses { get; }
    public string ServerStatus { get => _serverStatus; private set => SetField(ref _serverStatus, value); }
    public string ConnectionMessage { get => _connectionMessage; private set => SetField(ref _connectionMessage, value); }
    public string LastUpdated { get => _lastUpdated; private set => SetField(ref _lastUpdated, value); }

    public void Dispose()
    {
        _stopMonitoring.Cancel();
        _stopMonitoring.Dispose();
    }

    private async Task MonitorServerAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var snapshot = await _tcpClient.GetSnapshotAsync(cancellationToken);
                Logs.Clear();
                foreach (var log in snapshot.Logs.Where(log => !string.Equals(log.Endpoint, "monitor.snapshot", StringComparison.Ordinal)))
                    Logs.Add(log);

                ServerBindAddress = $"{snapshot.ServerAddress}:{snapshot.Port}";
                ServerStatus = "ĐANG LẮNG NGHE TCP";
                ConnectionMessage = "Đã gửi gói monitor.snapshot và nhận phản hồi qua TCP.";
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
