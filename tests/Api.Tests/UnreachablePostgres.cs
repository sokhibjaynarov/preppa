using System.Net;
using System.Net.Sockets;

namespace Oshpazim.Api.Tests;

internal static class UnreachablePostgres
{
    /// <summary>
    /// Connection string pointing at a loopback port that was free a moment ago,
    /// so the connection is refused instead of hitting a real database.
    /// </summary>
    public static string ConnectionString()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        return $"Host=127.0.0.1;Port={port};Database=oshpazim;Username=oshpazim;Password=unused;Timeout=2";
    }
}
