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
}
