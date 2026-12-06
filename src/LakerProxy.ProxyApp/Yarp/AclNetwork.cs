extern alias IPNetwork2;
using System.Net;
using System.Net.Sockets;
using Network = IPNetwork2::System.Net.IPNetwork2;

namespace LakerProxy.ProxyApp.Yarp
{
  /// <summary>
  /// Parses one acl entry (comment already stripped or not) into a network. An address
  /// without a prefix length is a single host (/32 or /128): IPNetwork2 on its own guesses
  /// the classful mask, turning "10.1.2.3" into 10.0.0.0/8 and an ipv6 address into a /64.
  /// Shared by the api validation and the proxy so both read an entry the same way.
  /// </summary>
  public static class AclNetwork
  {
    public static bool TryParse(string entry, out Network network)
    {
      network = null;
      var value = AclEntry.StripComment(entry);
      if (value.Length == 0)
        return false;

      if (IPAddress.TryParse(value, out var address))
      {
        // the remote address is compared in its ipv4 form, so store the entry that way too
        if (address.IsIPv4MappedToIPv6)
          address = address.MapToIPv4();
        var prefixLength = address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        return Network.TryParse($"{address}/{prefixLength}", out network);
      }

      return Network.TryParse(value, out network);
    }
  }
}
