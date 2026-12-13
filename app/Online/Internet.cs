using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Solana;

// Reaching a host from outside its local network: the UDP port opened on the router by UPnP, and the public address.
static class Internet
{
    public sealed record Result(string PublicAddress, bool Mapped);

    // Opens the UDP port on the router (UPnP, through Windows' own NAT service) and returns the public address.
    // Without UPnP the address comes from a public "what is my IP" service and the port is left to the user.
    public static Result Open(int port)
    {
        string address = "";
        bool mapped = false;
        try
        {
            var type = Type.GetTypeFromProgID("HNetCfg.NATUPnP");
            dynamic? nat = type == null ? null : Activator.CreateInstance(type);
            dynamic? mappings = nat?.StaticPortMappingCollection;  // null when no UPnP router answers
            string? local = LocalAddress();
            if (mappings != null && local != null)
            {
                dynamic mapping = mappings.Add(port, "UDP", port, local, true, "LeonidaOnline");
                address = (string)mapping.ExternalIPAddress;
                mapped = true;
            }
        }
        catch { }  // UPnP disabled, refused, or no router
        if (address.Length == 0 || !System.Net.IPAddress.TryParse(address, out _))
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
                address = http.GetStringAsync("https://api.ipify.org").GetAwaiter().GetResult().Trim();
            }
            catch { address = ""; }
        }
        return new Result(address, mapped);
    }

    public static void Close(int port)
    {
        try
        {
            var type = Type.GetTypeFromProgID("HNetCfg.NATUPnP");
            dynamic? nat = type == null ? null : Activator.CreateInstance(type);
            nat?.StaticPortMappingCollection?.Remove(port, "UDP");
        }
        catch { }
    }

    // The address of the network card that leads to the router.
    static string? LocalAddress() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString();
}
