using System.Net;
using System.Net.Sockets;

public class UdpSender
{
    private readonly UdpClient _client = new UdpClient();

    public void Send(byte[] bytes, string host, int port)
    {
        _client.Send(bytes, bytes.Length, host, port);
    }
}
