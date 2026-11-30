using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Lakerfield;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Yarp.Telemetry.Consumption;

namespace LakerProxy.ProxyApp.Yarp
{
  /// <summary>
  /// Live traffic counters of one website (or of the requests that matched no website).
  /// Everything is an Interlocked operation on a long: no locks, no allocations on the
  /// request path. Totals count since process start.
  /// </summary>
  public sealed class TrafficCounters
  {
    private long _activeRequests;
    private long _totalRequests;
    private long _activeWebSockets;
    private long _totalWebSockets;
    private long _activeConnections;
    private long _totalConnections;
    private long _bytesIn;
    private long _bytesOut;

    public long ActiveRequests => Volatile.Read(ref _activeRequests);
    public long TotalRequests => Volatile.Read(ref _totalRequests);
    public long ActiveWebSockets => Volatile.Read(ref _activeWebSockets);
    public long TotalWebSockets => Volatile.Read(ref _totalWebSockets);
    public long ActiveConnections => Volatile.Read(ref _activeConnections);
    public long TotalConnections => Volatile.Read(ref _totalConnections);
    public long BytesIn => Volatile.Read(ref _bytesIn);
    public long BytesOut => Volatile.Read(ref _bytesOut);

    public void RequestStarted(bool webSocket)
    {
      if (webSocket)
      {
        Interlocked.Increment(ref _activeWebSockets);
        Interlocked.Increment(ref _totalWebSockets);
      }
      else
      {
        Interlocked.Increment(ref _activeRequests);
        Interlocked.Increment(ref _totalRequests);
      }
    }

    public void RequestEnded(bool webSocket)
    {
      if (webSocket)
        Interlocked.Decrement(ref _activeWebSockets);
      else
        Interlocked.Decrement(ref _activeRequests);
    }

    public void ConnectionOpened()
    {
      Interlocked.Increment(ref _activeConnections);
      Interlocked.Increment(ref _totalConnections);
    }

    public void ConnectionClosed()
    {
      Interlocked.Decrement(ref _activeConnections);
    }

    public void AddBytes(bool isRequest, long count)
    {
      if (count <= 0)
        return;
      if (isRequest)
        Interlocked.Add(ref _bytesIn, count);
      else
        Interlocked.Add(ref _bytesOut, count);
    }
  }

  /// <summary>
  /// Per-request bookkeeping for the byte counters: YARP reports the running total of a
  /// body transfer, so the consumer needs the previously seen total to book only the growth.
  /// Request and response bodies are copied concurrently but each touches its own field.
  /// </summary>
  public sealed class TrafficRequestState
  {
    public TrafficCounters Counters { get; }
    public long BytesIn;
    public long BytesOut;

    public TrafficRequestState(TrafficCounters counters)
    {
      Counters = counters;
    }
  }

  /// <summary>
  /// In-memory traffic counters per website for this server process. Nothing is persisted;
  /// the management api exposes a snapshot and the manager derives rates from two snapshots.
  /// </summary>
  public sealed class TrafficStats
  {
    public static readonly object ItemKey = new object();

    private readonly ConcurrentDictionary<ShortGuid, TrafficCounters> _websites = new();

    public DateTime StartedAt { get; } = DateTime.UtcNow;

    /// <summary>
    /// Requests whose hostname matched no website (scanners, bare ip, fallback 404).
    /// </summary>
    public TrafficCounters Unknown { get; } = new();

    public IReadOnlyDictionary<ShortGuid, TrafficCounters> Websites => _websites;

    public TrafficCounters For(ShortGuid websiteId)
    {
      if (ShortGuid.IsEmpty(websiteId))
        return Unknown;
      return _websites.GetOrAdd(websiteId, static _ => new TrafficCounters());
    }

    public static TrafficRequestState? GetRequestState(HttpContext? context)
    {
      if (context != null && context.Items.TryGetValue(ItemKey, out var value) && value is TrafficRequestState state)
        return state;
      return null;
    }
  }

  /// <summary>
  /// Counts requests and websocket upgrades per website; sits directly behind the website
  /// selection so redirects and static sites are counted too, not only proxied requests.
  /// </summary>
  public class WebsiteTrafficMiddleware
  {
    private readonly RequestDelegate _next;
    private readonly TrafficStats _stats;

    public WebsiteTrafficMiddleware(RequestDelegate next, TrafficStats stats)
    {
      _next = next;
      _stats = stats;
    }

    public async Task Invoke(HttpContext context)
    {
      var counters = _stats.For(context.GetWebsite()?.Website.Id ?? ShortGuid.Empty);
      var webSocket = IsWebSocketRequest(context);

      context.Items[TrafficStats.ItemKey] = new TrafficRequestState(counters);
      counters.RequestStarted(webSocket);
      try
      {
        await _next(context);
      }
      finally
      {
        counters.RequestEnded(webSocket);
      }
    }

    /// <summary>
    /// HttpContext.WebSockets.IsWebSocketRequest is always false without UseWebSockets in the
    /// pipeline (YARP does the upgrade itself), so look at the request the way YARP does:
    /// HTTP/1.1 GET with Upgrade: websocket, or an HTTP/2+ extended CONNECT with :protocol websocket.
    /// </summary>
    internal static bool IsWebSocketRequest(HttpContext context)
    {
      var request = context.Request;
      if (HttpMethods.IsConnect(request.Method))
      {
        var connect = context.Features.Get<IHttpExtendedConnectFeature>();
        return connect != null
          && connect.IsExtendedConnect
          && string.Equals(connect.Protocol, "websocket", StringComparison.OrdinalIgnoreCase);
      }

      if (!HttpMethods.IsGet(request.Method))
        return false;

      foreach (var upgrade in request.Headers.Upgrade)
      {
        if (string.Equals(upgrade?.Trim(), "websocket", StringComparison.OrdinalIgnoreCase))
          return true;
      }
      return false;
    }
  }

  /// <summary>
  /// Books the bytes YARP copies for proxied requests (request body = in, response body
  /// = out, websocket streams included) on the website of the current request. YARP raises
  /// these events on the request's own execution context, so the http context accessor
  /// resolves the right request. Static sites and redirects are not covered.
  /// </summary>
  public sealed class TrafficTelemetryConsumer : IForwarderTelemetryConsumer
  {
    private readonly IHttpContextAccessor _httpContextAccessor;

    public TrafficTelemetryConsumer(IHttpContextAccessor httpContextAccessor)
    {
      _httpContextAccessor = httpContextAccessor;
    }

    public void OnContentTransferring(DateTime timestamp, bool isRequest, long contentLength, long iops, TimeSpan readTime, TimeSpan writeTime)
    {
      Record(isRequest, contentLength);
    }

    public void OnContentTransferred(DateTime timestamp, bool isRequest, long contentLength, long iops, TimeSpan readTime, TimeSpan writeTime, TimeSpan firstReadTime)
    {
      Record(isRequest, contentLength);
    }

    private void Record(bool isRequest, long contentLength)
    {
      var state = TrafficStats.GetRequestState(_httpContextAccessor.HttpContext);
      if (state == null)
        return;

      // contentLength is the running total of this transfer
      ref var seen = ref (isRequest ? ref state.BytesIn : ref state.BytesOut);
      var delta = contentLength - seen;
      if (delta <= 0)
        return;
      seen = contentLength;
      state.Counters.AddBytes(isRequest, delta);
    }
  }

  public static class TrafficStatsExtensions
  {
    public static IApplicationBuilder UseWebsiteTraffic(this IApplicationBuilder app)
    {
      return app.UseMiddleware<WebsiteTrafficMiddleware>();
    }
  }
}
