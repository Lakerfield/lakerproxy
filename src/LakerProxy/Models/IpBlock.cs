using System;
using Lakerfield;

namespace LakerProxy.Models
{
  /// <summary>
  /// A blocked ip address or network, made by hand or by a server itself. Every proxy server
  /// that shares the database follows this collection and refuses the address.
  /// </summary>
  public class IpBlock : IId
  {
    /// <summary>Until this moment (utc) is a block that never runs out.</summary>
    public static readonly DateTime Permanent = DateTime.MaxValue;

    public ShortGuid Id { get; set; }

    /// <summary>
    /// What is blocked, unique: an ipv4 address, the /64 of an ipv6 address ("prefix::/64")
    /// or a network as "network/prefix" with the host bits cleared.
    /// </summary>
    public string Address { get; set; } = "";

    /// <summary>
    /// Utc. The document is removed by the database once this has passed; Permanent for a
    /// block without an end.
    /// </summary>
    public DateTime ExpiresAt { get; set; }

    /// <summary>Who or what made the block: manual, auth-failure, suspicious-request.</summary>
    public string Source { get; set; } = "";

    public string Reason { get; set; } = "";

    /// <summary>Name of the server that made the block.</summary>
    public string Server { get; set; } = "";

    /// <summary>Utc</summary>
    public DateTime CreatedAt { get; set; }

    public static bool IsPermanent(DateTime expiresAt)
    {
      return expiresAt.Year >= 9999;
    }
  }
}
