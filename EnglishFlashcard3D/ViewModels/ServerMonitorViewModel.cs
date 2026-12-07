using System.Collections.ObjectModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using EnglishFlashcard3D.Models;
using EnglishFlashcard3D.Services;

namespace EnglishFlashcard3D.ViewModels;

public sealed class ServerMonitorViewModel : BaseViewModel, IDisposable
{
    private readonly ApiClientService _apiClient = new();
    private readonly CancellationTokenSource _stopStreaming = new();
    private string _serverStatus = "Đang kết nối...";
    private string _connectionMessage = "Đang chờ phản hồi từ API.";
    private string _lastUpdated = "";

    public ServerMonitorViewModel()
    {
        ApiAddress = _apiClient.BaseAddress?.ToString() ?? "Chưa cấu hình địa chỉ API";
        LocalIpv4Addresses = GetLocalIpv4Addresses();
        _ = ListenForServerEventsAsync(_stopStreaming.Token);
    }

    public ObservableCollection<ApiLogItem> Logs { get; } = new();
    public string ApiAddress { get; }
    public string LocalIpv4Addresses { get; }
    public string ServerStatus { get => _serverStatus; private set => SetField(ref _serverStatus, value); }
    public string ConnectionMessage { get => _connectionMessage; private set => SetField(ref _connectionMessage, value); }
    public string LastUpdated { get => _lastUpdated; private set => SetField(ref _lastUpdated, value); }

    public void Dispose()
    {
        _stopStreaming.Cancel();
        _stopStreaming.Dispose();
    }

    private async Task ListenForServerEventsAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await _apiClient.StreamServerEventsAsync(HandleServerEvent, cancellationToken);
                if (!cancellationToken.IsCancellationRequested)
                    throw new HttpRequestException("Luồng sự kiện từ server đã đóng.");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (HttpRequestException)
            {
                ServerStatus = "NGẮT KẾT NỐI";
                ConnectionMessage = "Mất kết nối với API; đang thử kết nối lại...";
            }
            catch (IOException)
            {
                ServerStatus = "NGẮT KẾT NỐI";
                ConnectionMessage = "Luồng log bị ngắt; đang thử kết nối lại...";
            }
            catch (TaskCanceledException)
            {
                ServerStatus = "NGẮT KẾT NỐI";
                ConnectionMessage = "Kết nối luồng log hết thời gian; đang thử kết nối lại...";
            }
            catch (JsonException)
            {
                ServerStatus = "LỖI DỮ LIỆU";
                ConnectionMessage = "API gửi sự kiện giám sát không đúng định dạng; đang thử kết nối lại...";
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    private void HandleServerEvent(ServerMonitorEvent serverEvent)
    {
        if (serverEvent.Type == "snapshot" && serverEvent.Logs is not null)
        {
            Logs.Clear();
            foreach (var log in serverEvent.Logs)
                Logs.Add(log);
        }
        else if (serverEvent.Type == "log" && serverEvent.Log is not null
                 && !Logs.Any(existing => existing.Id == serverEvent.Log.Id))
        {
            Logs.Insert(0, serverEvent.Log);
            while (Logs.Count > 100)
                Logs.RemoveAt(Logs.Count - 1);
        }
        else
        {
            return;
        }

        ServerStatus = "ĐANG HOẠT ĐỘNG";
        ConnectionMessage = "Đang nhận log trực tiếp từ server.";
        LastUpdated = DateTime.Now.ToString("HH:mm:ss.fff");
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
