using System.Net;
using System.Net.Sockets;

namespace LakerProxy.ProxyApp.Security;

/// <summary>
/// What to block or unblock, as the api and the database write it.
/// </summary>
public static class BlockTarget
{
  /// <summary>
  /// Reads an ip address, or a network as "address/prefix". A range prefix comes back for a
  /// network; without one it is a single address (ipv6: its /64, so "/64" and "/32" on ipv4
  /// are single addresses too). With subnet an address without a prefix means its /24 (ipv4)
  /// or /48 (ipv6).
  /// </summary>
  public static bool TryParse(string text, bool subnet, out IPAddress address, out int? rangePrefix, out string error)
  {
    address = null;
    rangePrefix = null;
    error = null;

    var input = (text ?? "").Trim();
    var addressText = input;
    int? prefix = null;

    var slash = input.IndexOf('/');
    if (slash >= 0)
    {
      addressText = input.Substring(0, slash);
      if (!int.TryParse(input.Substring(slash + 1), out var parsed))
      {
        error = $"Cannot parse '{input}' as ip address or network";
        return false;
      }
      prefix = parsed;
    }

    if (!IPAddress.TryParse(addressText, out address))
    {
      error = $"Cannot parse '{input}' as ip address or network";
      return false;
    }
    if (address.IsIPv4MappedToIPv6)
      address = address.MapToIPv4();

    var ipv4 = address.AddressFamily == AddressFamily.InterNetwork;
    if (!ipv4 && address.AddressFamily != AddressFamily.InterNetworkV6)
    {
      error = $"'{input}' is not an ipv4 or ipv6 address";
      return false;
    }

    if (prefix == null && subnet)
      prefix = ipv4 ? 24 : 48;
    if (prefix == null)
      return true;

    var single = ipv4 ? 32 : 64;
    var minimum = ipv4 ? MaliciousIpBlocklist.MinIpv4RangePrefix : MaliciousIpBlocklist.MinIpv6RangePrefix;
    if (prefix == single)
      return true;
    if (prefix < minimum || prefix > single)
    {
      error = ipv4
        ? $"An ipv4 network must be between /{minimum} and /32"
        : $"An ipv6 network must be between /{minimum} and /64 (ipv6 is judged on its first 64 bits)";
      return false;
    }

    rangePrefix = prefix;
    return true;
  }
}
