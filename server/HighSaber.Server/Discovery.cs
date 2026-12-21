using System.Net;
using System.Net.Sockets;
using System.Text;

namespace HighSaber.Server;

/// <summary>Answers a headset that asks the home network where HighSaber is.</summary>
public sealed class Discovery(int port, int httpPort, ILogger<Discovery> log) : BackgroundService
{
    public const string Question = "HIGHSABER?", Answer = "HIGHSABER! ";

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        try
        {
            using var socket = new UdpClient(port);
            while (!stopping.IsCancellationRequested)
            {
                UdpReceiveResult asked;
                try { asked = await socket.ReceiveAsync(stopping); }
                catch (SocketException) { continue; } // The last one asking went away
                if (Encoding.ASCII.GetString(asked.Buffer) != Question) continue;
                try { await socket.SendAsync(Encoding.ASCII.GetBytes(Answer + httpPort), asked.RemoteEndPoint, stopping); }
                catch (SocketException) { }
            }
        }
        catch (SocketException e)
        {
            log.LogWarning("Headsets can't find this PC by themselves ({Reason}). Type its address in the mod's settings.", e.Message);
        }
    }

    /// <summary>This PC's addresses on the home network, for the link page.</summary>
    public static string[] LocalAddresses() =>
        [.. System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up && n.GetIPProperties().GatewayAddresses.Count > 0)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a)).Select(a => a.ToString()).Distinct()];
}
