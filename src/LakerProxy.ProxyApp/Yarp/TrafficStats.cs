using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Channels;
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
  /// One request in progress. Carries the bookkeeping for the byte counters (YARP reports the
  /// running total of a body transfer, so the consumer needs the previously seen total to book
  /// only the growth; request and response bodies are copied concurrently but each touches its
  /// own field) and what the list of open requests shows. The request data is copied at the
  /// start: other threads read it while the HttpContext itself is not thread safe.
  /// </summary>
  public sealed class TrafficRequestState
  {
    private readonly IHttpRequestLifetimeFeature? _lifetime;
    private int _filterPassed;
    private bool _ended;

    public TrafficCounters Counters { get; }
    public long BytesIn;
    public long BytesOut;

    public long Id { get; }
    public ShortGuid WebsiteId { get; }
    public IPAddress? RemoteIp { get; }
    public string Host { get; }
    public string Method { get; }
    public string Path { get; }
    public string Protocol { get; }
    public bool Https { get; }
    public bool WebSocket { get; }
    public DateTime StartedAt { get; } = DateTime.UtcNow;

    public TrafficRequestState(long id, TrafficCounters counters, ShortGuid websiteId, bool webSocket, HttpContext context)
    {
      Id = id;
      Counters = counters;
      WebsiteId = websiteId;
      WebSocket = webSocket;

      var ip = context.Connection.RemoteIpAddress;
      RemoteIp = ip != null && ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;

      // without the query string: it tends to carry tokens
      var request = context.Request;
      Host = request.Host.Value ?? "";
      Method = request.Method;
      Path = request.Path.Value ?? "";
      Protocol = request.Protocol;
      Https = request.IsHttps;

      _lifetime = context.Features.Get<IHttpRequestLifetimeFeature>();
    }

    /// <summary>
    /// True once the website filter let this request through. Requests that end before the
    /// filter (acme validation) or that it refused are never re-checked.
    /// </summary>
    public bool FilterPassed => Volatile.Read(ref _filterPassed) != 0;

    /// <summary>
    /// Interlocked on purpose: the full memory barrier makes sure that either the re-check
    /// after a reload sees this flag, or the request sees that its website was replaced.
    /// </summary>
    public void MarkFilterPassed()
    {
      Interlocked.Exchange(ref _filterPassed, 1);
    }

    /// <summary>
    /// Drops the request from another thread; false when it had already ended. The lock keeps
    /// the request from ending halfway: the server reuses its request objects, an abort after
    /// the end could hit the next request on the same connection.
    /// </summary>
    public bool Abort()
    {
      lock (this)
      {
        if (_ended || _lifetime == null)
          return false;
        _lifetime.Abort();
        return true;
      }
    }

    public void End()
    {
      lock (this)
        _ended = true;
    }
  }

  /// <summary>
  /// The start or the end of a request, for the live listeners.
  /// </summary>
  public sealed class TrafficRequestEvent
  {
    public TrafficRequestState Request { get; }
    public bool Ended { get; }
    /// <summary>Only with an end; what the response said, also when the client was gone by then.</summary>
    public int StatusCode { get; }
    /// <summary>Only with an end: the connection was dropped, by the client or by the server.</summary>
    public bool Aborted { get; }
    public DateTime Timestamp { get; } = DateTime.UtcNow;

    public TrafficRequestEvent(TrafficRequestState request, bool ended, int statusCode, bool aborted)
    {
      Request = request;
      Ended = ended;
      StatusCode = statusCode;
      Aborted = aborted;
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

    // every request in progress, for the list in the manager and for the acl re-check after
    // a reload. One add and one remove per request.
    private readonly ConcurrentDictionary<long, TrafficRequestState> _openRequests = new();
    private long _lastRequestId;

    public int OpenRequestCount => _openRequests.Count;

    /// <summary>
    /// The requests in progress, without locking the dictionary: a request that starts or ends
    /// while enumerating may or may not be included.
    /// </summary>
    public IEnumerable<TrafficRequestState> OpenRequests()
    {
      foreach (var pair in _openRequests)
        yield return pair.Value;
    }

    public TrafficRequestState RequestStarted(HttpContext context, ShortGuid websiteId, bool webSocket)
    {
      var state = new TrafficRequestState(Interlocked.Increment(ref _lastRequestId), For(websiteId), websiteId, webSocket, context);
      _openRequests[state.Id] = state;
      state.Counters.RequestStarted(webSocket);
      Publish(state, ended: false, statusCode: 0, aborted: false);
      return state;
    }

    public void RequestEnded(TrafficRequestState state, int statusCode, bool aborted)
    {
      _openRequests.TryRemove(state.Id, out _);
      state.End();
      state.Counters.RequestEnded(state.WebSocket);
      Publish(state, ended: true, statusCode, aborted);
    }

    // live listeners (the request stream of the management api). Copy on write: without a
    // listener a request pays one volatile read and nothing else.
    private readonly object _subscribersLock = new object();
    private ChannelWriter<TrafficRequestEvent>[] _subscribers = Array.Empty<ChannelWriter<TrafficRequestEvent>>();

    private void Publish(TrafficRequestState state, bool ended, int statusCode, bool aborted)
    {
      var subscribers = Volatile.Read(ref _subscribers);
      if (subscribers.Length == 0)
        return;

      var requestEvent = new TrafficRequestEvent(state, ended, statusCode, aborted);
      foreach (var subscriber in subscribers)
        subscriber.TryWrite(requestEvent);
    }

    /// <summary>
    /// Every request start and end from now on is written to the channel (never blocking, the
    /// channel decides what happens when it is full) until the subscription is disposed.
    /// </summary>
    public IDisposable Subscribe(ChannelWriter<TrafficRequestEvent> writer)
    {
      lock (_subscribersLock)
      {
        var subscribers = new List<ChannelWriter<TrafficRequestEvent>>(_subscribers) { writer };
        Volatile.Write(ref _subscribers, subscribers.ToArray());
      }
      return new Subscription(this, writer);
    }

    private sealed class Subscription : IDisposable
    {
      private readonly TrafficStats _stats;
      private readonly ChannelWriter<TrafficRequestEvent> _writer;

      public Subscription(TrafficStats stats, ChannelWriter<TrafficRequestEvent> writer)
      {
        _stats = stats;
        _writer = writer;
      }

      public void Dispose()
      {
        lock (_stats._subscribersLock)
        {
          var subscribers = new List<ChannelWriter<TrafficRequestEvent>>(_stats._subscribers);
          subscribers.Remove(_writer);
          Volatile.Write(ref _stats._subscribers, subscribers.ToArray());
        }
      }
    }

    public static TrafficRequestState? GetRequestState(HttpContext? context)
    {
      if (context != null && context.Items.TryGetValue(ItemKey, out var value) && value is TrafficRequestState state)
        return state;
      return null;
    }
  }

  /// <summary>
  /// Counts requests and websocket upgrades per website and keeps the list of open requests; sits directly behind the website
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
      var websiteId = context.GetWebsite()?.Website.Id ?? ShortGuid.Empty;
      var state = _stats.RequestStarted(context, websiteId, IsWebSocketRequest(context));

      context.Items[TrafficStats.ItemKey] = state;
      try
      {
        await _next(context);
      }
      finally
      {
        _stats.RequestEnded(state, context.Response.StatusCode, context.RequestAborted.IsCancellationRequested);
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
