using System;
using System.Collections.Generic;

namespace LakerProxy.WebApi.Models
{
  /// <summary>
  /// Snapshot of the in-memory traffic counters of the server that answered the request.
  /// Totals count since <see cref="StartedAt"/>; rates are derived by the client from
  /// two snapshots using <see cref="Timestamp"/>.
  /// </summary>
  public class ServerTraffic
  {
    public DateTime Timestamp { get; set; }
    public DateTime StartedAt { get; set; }

    /// <summary>
    /// Requests whose hostname matched no website.
    /// </summary>
    public WebsiteTraffic Unknown { get; set; } = new WebsiteTraffic();

    /// <summary>
    /// Only websites that had traffic since the server started are listed.
    /// </summary>
    public List<WebsiteTraffic> Websites { get; set; } = new List<WebsiteTraffic>();
  }

  public class WebsiteTraffic
  {
    public string WebsiteId { get; set; } = "";

    /// <summary>Plain http requests in progress (websocket upgrades excluded).</summary>
    public long ActiveRequests { get; set; }
    public long TotalRequests { get; set; }

    /// <summary>Open websocket sessions.</summary>
    public long ActiveWebSockets { get; set; }
    public long TotalWebSockets { get; set; }

    /// <summary>Open TLS connections selected by SNI for this hostname (port 80 not counted).</summary>
    public long ActiveConnections { get; set; }
    public long TotalConnections { get; set; }

    /// <summary>Bytes copied by the proxy: request bodies in, response bodies out. Forwarded websites only.</summary>
    public long BytesIn { get; set; }
    public long BytesOut { get; set; }
  }

  public class OpenRequest
  {
    /// <summary>Sequence number since the server started.</summary>
    public long Id { get; set; }

    /// <summary>Empty when the hostname matched no website.</summary>
    public string WebsiteId { get; set; } = "";

    public string RemoteIp { get; set; } = "";
    public string Host { get; set; } = "";
    public string Method { get; set; } = "";

    /// <summary>Without the query string.</summary>
    public string Path { get; set; } = "";

    public string Protocol { get; set; } = "";
    public bool Https { get; set; }
    public bool WebSocket { get; set; }
    public DateTime StartedAt { get; set; }

    /// <summary>Bytes copied by the proxy for this request so far. Forwarded websites only.</summary>
    public long BytesIn { get; set; }
    public long BytesOut { get; set; }
  }

  /// <summary>
  /// One event of the live request stream. The stream opens with a "start" for every request
  /// already in progress, then one "live", then a "start" and an "end" per request as they happen.
  /// </summary>
  public class RequestEvent
  {
    public const string TypeStart = "start";
    public const string TypeEnd = "end";
    public const string TypeLive = "live";

    public string Type { get; set; } = "";

    /// <summary>Server clock, when it happened.</summary>
    public DateTime Timestamp { get; set; }

    /// <summary>Not set with "live". With an "end" the byte counts are final.</summary>
    public OpenRequest Request { get; set; }

    /// <summary>Only with "end".</summary>
    public int StatusCode { get; set; }

    /// <summary>Only with "end": the connection was dropped, by the client or by the server.</summary>
    public bool Aborted { get; set; }
  }

  public class BlockAddressRequest
  {
    /// <summary>An ip address (ipv6: its /64), or a network as "address/prefix": ipv4 /8 to /32, ipv6 /16 to /64.</summary>
    public string Address { get; set; } = "";

    /// <summary>0 or less: until the server restarts.</summary>
    public int Minutes { get; set; }

    /// <summary>Optional: why, shown in the list of blocked addresses.</summary>
    public string Reason { get; set; } = "";

    /// <summary>For an address without a prefix: block its whole network, the /24 of an ipv4 address or the /48 of an ipv6 address.</summary>
    public bool Subnet { get; set; }

    /// <summary>A block that exists keeps its source and reason, only its end moves (never earlier).</summary>
    public bool Extend { get; set; }
  }

  /// <summary>
  /// An address the server refuses because of a block made by hand or by the server itself
  /// (repeated login failures); addresses from the blocklist feeds are not listed.
  /// </summary>
  public class BlockedAddress
  {
    /// <summary>An ipv4 address, or an ipv6 /64 network written as "prefix::/64".</summary>
    public string Address { get; set; } = "";

    /// <summary>Utc; not set: until the server restarts.</summary>
    public DateTime? ExpiresAt { get; set; }

    /// <summary>Utc, when the block was first made.</summary>
    public DateTime? CreatedAt { get; set; }

    /// <summary>Who or what blocked: "manual", "auth-failure", "suspicious-request" or "feed".</summary>
    public string Source { get; set; } = "";

    /// <summary>Why, in words: e.g. the request that triggered it; for a feed entry the url of the feed.</summary>
    public string Reason { get; set; } = "";

    /// <summary>
    /// An entry of a blocklist feed: in force while the feed lists it and not to be lifted by
    /// hand. Its address can be a network of any size, e.g. "1.2.3.0/24".
    /// </summary>
    public bool FromFeed { get; set; }

    /// <summary>Requests refused because of this block.</summary>
    public long BlockedRequests { get; set; }

    /// <summary>Connections refused before the tls handshake because of this block.</summary>
    public long BlockedConnections { get; set; }
  }

  /// <summary>
  /// One blocklist feed of the server and how its last download went.
  /// </summary>
  public class BlocklistFeedStatus
  {
    public string Url { get; set; } = "";

    /// <summary>Addresses and networks the feed lists now.</summary>
    public int Entries { get; set; }

    /// <summary>False for a large feed: its entries are left out of the address list.</summary>
    public bool EntriesListed { get; set; }

    /// <summary>Utc; not set: no download succeeded since the server started.</summary>
    public DateTime? LastSuccess { get; set; }

    /// <summary>Why the last download failed, empty when it succeeded; the last content stays in force.</summary>
    public string LastError { get; set; } = "";

    public long BlockedRequests { get; set; }
    public long BlockedConnections { get; set; }
  }

  public class BlockedAddresses
  {
    /// <summary>The blocks made at runtime first, then the entries of the (small) feeds.</summary>
    public List<BlockedAddress> Addresses { get; set; } = new List<BlockedAddress>();

    public List<BlocklistFeedStatus> Feeds { get; set; } = new List<BlocklistFeedStatus>();

    /// <summary>
    /// What the blocklist feeds refused together since the server started; their addresses
    /// are not listed one by one.
    /// </summary>
    public long FeedBlockedRequests { get; set; }
    public long FeedBlockedConnections { get; set; }
  }

  public class BlockAddressResult
  {
    public string Address { get; set; } = "";

    /// <summary>Whether the address is refused now; after an unblock still true when a blocklist feed lists it.</summary>
    public bool Blocked { get; set; }

    /// <summary>Open requests that were dropped because of the block.</summary>
    public int DroppedRequests { get; set; }
  }
}
