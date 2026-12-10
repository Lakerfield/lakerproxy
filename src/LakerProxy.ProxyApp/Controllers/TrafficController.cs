using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Lakerfield.Runtime;
using LakerProxy.ProxyApp.ApiExtensions;
using LakerProxy.ProxyApp.Security;
using LakerProxy.ProxyApp.Yarp;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using ApiEntity = LakerProxy.WebApi.Models.ServerTraffic;
using ApiWebsiteEntity = LakerProxy.WebApi.Models.WebsiteTraffic;
using ApiRequestEntity = LakerProxy.WebApi.Models.OpenRequest;
using ApiRequestEvent = LakerProxy.WebApi.Models.RequestEvent;
using ApiBlockRequest = LakerProxy.WebApi.Models.BlockAddressRequest;
using ApiBlockedAddress = LakerProxy.WebApi.Models.BlockedAddress;
using ApiBlockedAddresses = LakerProxy.WebApi.Models.BlockedAddresses;
using ApiFeedStatus = LakerProxy.WebApi.Models.BlocklistFeedStatus;
using ApiBlockResult = LakerProxy.WebApi.Models.BlockAddressResult;
using ApiError = LakerProxy.WebApi.Models.ApiError;

namespace LakerProxy.ProxyApp.Controllers
{
#if DEBUG
  [Asp.Versioning.ApiVersion("1")]
#endif
  [ApiController]
  [Route("api/v1/traffic")]
  public class TrafficController : AWebApiControllerBase
  {
    private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(20);
    private const int StreamBufferSize = 10_000;
    private const int MaxListedFeedEntries = 300;

    private readonly TrafficStats _traffic;
    private readonly MaliciousIpBlocklist _blocklist;

    public TrafficController(AppServices services, TrafficStats traffic, MaliciousIpBlocklist blocklist) : base(services)
    {
      _traffic = traffic;
      _blocklist = blocklist;
    }


    // GET: api/v1/traffic
    [HttpGet("", Name = RouteNames.TrafficGet)]
    [ProducesResponseType(typeof(ApiEntity), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Get()
    {
      var (success, user, error) = await GetUser(ApiUserRights.RoleFullAccess);
      if (!success)
        return error;
      try
      {
        var result = new ApiEntity()
        {
          Timestamp = DateTime.UtcNow,
          StartedAt = _traffic.StartedAt,
          Unknown = ToWeb("", _traffic.Unknown),
          Websites = _traffic.Websites
            .Select(kv => ToWeb(kv.Key, kv.Value))
            .ToList(),
        };
        return Ok(result);
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    // GET: api/v1/traffic/requests/stream (server-sent events)
    /// <summary>
    /// Live stream of the requests: first a "start" for every request in progress, then "live",
    /// then a "start" and an "end" per request as they happen. With a website id only that website.
    /// </summary>
    [HttpGet("requests/stream", Name = RouteNames.TrafficStreamRequests)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> StreamRequests(string websiteId = null)
    {
      var (success, user, error) = await GetUser(ApiUserRights.RoleFullAccess);
      if (!success)
        return error;

      var ct = HttpContext.RequestAborted;

      Response.ContentType = "text/event-stream";
      Response.Headers.CacheControl = "no-cache";
      Response.Headers["X-Accel-Buffering"] = "no";

      // Requests never wait for a slow listener. A listener that falls so far behind that
      // events are lost would keep ended requests on screen as open, so its stream is closed
      // instead: the client reconnects and starts over from a fresh snapshot.
      var overflow = new StrongBox<bool>();
      var channel = Channel.CreateBounded<TrafficRequestEvent>(new BoundedChannelOptions(StreamBufferSize)
      {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true,
      }, _ => overflow.Value = true);

      bool Wanted(TrafficRequestState request)
      {
        return string.IsNullOrEmpty(websiteId) || (string)request.WebsiteId == websiteId;
      }

      // Subscribe before the snapshot so nothing falls in the gap; a request in both is
      // recognised by the client on its id
      using var subscription = _traffic.Subscribe(channel.Writer);

      try
      {
        foreach (var request in _traffic.OpenRequests().Where(Wanted).OrderBy(r => r.Id))
          await Response.WriteAsync(BuildEventFrame(ApiRequestEvent.TypeStart, request.StartedAt, request, 0, false), ct);
        await Response.WriteAsync(BuildEventFrame(ApiRequestEvent.TypeLive, DateTime.UtcNow, null, 0, false), ct);
        await Response.Body.FlushAsync(ct);

        // the heartbeat is an event like any other (without a request), so the loop only reads the channel
        using var heartbeat = System.Reactive.Linq.Observable.Interval(HeartbeatInterval)
          .Subscribe(_ => channel.Writer.TryWrite(null));

        while (!overflow.Value && await channel.Reader.WaitToReadAsync(ct))
        {
          while (channel.Reader.TryRead(out var requestEvent))
          {
            if (requestEvent == null)
            {
              await Response.WriteAsync(": keep-alive\n\n", ct);
              continue;
            }
            if (!Wanted(requestEvent.Request))
              continue;
            var type = requestEvent.Ended ? ApiRequestEvent.TypeEnd : ApiRequestEvent.TypeStart;
            await Response.WriteAsync(BuildEventFrame(type, requestEvent.Timestamp, requestEvent.Request, requestEvent.StatusCode, requestEvent.Aborted), ct);
          }
          await Response.Body.FlushAsync(ct);
        }
      }
      catch (OperationCanceledException)
      {
        // client disconnected
      }

      return new EmptyResult();
    }

    private static string BuildEventFrame(string type, DateTime timestamp, TrafficRequestState request, int statusCode, bool aborted)
    {
      var json = JsonSerializer.Serialize(new ApiRequestEvent()
      {
        Type = type,
        Timestamp = timestamp,
        Request = request == null ? null : ToWeb(request),
        StatusCode = statusCode,
        Aborted = aborted,
      }, JsonOptions);
      return $"data: {json}\n\n";
    }


    // GET: api/v1/traffic/block
    /// <summary>
    /// The blocks in force on this server: first those made by hand or by the server itself
    /// (repeated login failures, suspicious requests), soonest to expire first, then the entries
    /// of the blocklist feeds. Every feed is listed with its status and totals; the entries of
    /// a large feed are left out.
    /// </summary>
    [HttpGet("block", Name = RouteNames.TrafficGetBlocks)]
    [ProducesResponseType(typeof(ApiBlockedAddresses), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetBlocks()
    {
      var (success, user, error) = await GetUser(ApiUserRights.RoleFullAccess);
      if (!success)
        return error;
      try
      {
        var addresses = _blocklist.GetRuntimeBlocks()
          .OrderBy(b => b.ExpiresAtUtc ?? DateTime.MaxValue)
          .ThenBy(b => b.Address, StringComparer.Ordinal)
          .Select(b => new ApiBlockedAddress()
          {
            Address = b.Address,
            ExpiresAt = b.ExpiresAtUtc,
            CreatedAt = b.CreatedAtUtc,
            Source = b.Source,
            Reason = b.Reason,
            BlockedRequests = b.BlockedRequests,
            BlockedConnections = b.BlockedConnections,
          })
          .ToList();

        // the entries of a feed are listed one by one as long as the feed is small; a large
        // feed only shows up in the feed list with its totals
        var feeds = new List<ApiFeedStatus>();
        foreach (var feed in _blocklist.FeedCatalog.Feeds)
        {
          var listed = feed.Entries.Count <= MaxListedFeedEntries;
          feeds.Add(new ApiFeedStatus()
          {
            Url = feed.Url,
            Entries = feed.Entries.Count,
            EntriesListed = listed,
            LastSuccess = feed.LastSuccessUtc,
            LastError = feed.LastError,
            BlockedRequests = feed.Counters.Requests,
            BlockedConnections = feed.Counters.Connections,
          });

          if (!listed)
            continue;
          addresses.AddRange(feed.Entries.Select(entry => new ApiBlockedAddress()
          {
            Address = entry.Text,
            Source = BlockSource.Feed,
            Reason = feed.Url,
            FromFeed = true,
            BlockedRequests = entry.Counters.Requests,
            BlockedConnections = entry.Counters.Connections,
          }));
        }

        return Ok(new ApiBlockedAddresses()
        {
          Addresses = addresses,
          Feeds = feeds,
          FeedBlockedRequests = _blocklist.FeedBlockedRequests,
          FeedBlockedConnections = _blocklist.FeedBlockedConnections,
        });
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    // POST: api/v1/traffic/block
    /// <summary>
    /// Refuses an address or a network on this server for a number of minutes, or until the
    /// server restarts, and drops its open requests. The address is an ip address (ipv6: its
    /// whole /64) or a network as "address/prefix": ipv4 from /8, ipv6 from /16 to /64. With
    /// Subnet an address without a prefix means its /24 (ipv4) or /48 (ipv6). The block lives
    /// in memory of this server. A block that exists is only ever made longer; with Extend it
    /// keeps its source and reason.
    /// </summary>
    [HttpPost("block", Name = RouteNames.TrafficBlock)]
    [ProducesResponseType(typeof(ApiBlockResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Block([FromBody] ApiBlockRequest value)
    {
      var (success, user, error) = await GetUser(ApiUserRights.RoleFullAccess);
      if (!success)
        return error;
      try
      {
        if (!TryParseBlockTarget(value?.Address, value?.Subnet ?? false, out var address, out var rangePrefix, out var parseError))
          return GenerateErrorBadRequest("address", parseError);
        // a network is not refused for an allow listed address in it: those stay allowed anyway
        if (rangePrefix == null && _blocklist.IsAllowed(address))
          return GenerateErrorBadRequest("address", $"{address} is on the allow list of the server and cannot be blocked");
        // an address that is blocked already goes on: a block is only ever extended, so a
        // temporary one (login failures) can be made longer or permanent by hand

        var reason = (value.Reason ?? "").Trim();
        if (reason.Length > 200)
          reason = reason.Substring(0, 200);
        reason = reason.Length > 0
          ? $"{reason} (blocked from {HttpContext.Connection.RemoteIpAddress})"
          : $"blocked from {HttpContext.Connection.RemoteIpAddress}";

        var duration = value.Minutes > 0 ? TimeSpan.FromMinutes(value.Minutes) : (TimeSpan?)null;
        string blocked;
        if (rangePrefix != null)
        {
          blocked = _blocklist.BlockRange(address, rangePrefix.Value, duration, BlockSource.Manual, reason, value.Extend);
        }
        else
        {
          blocked = address.ToString();
          if (duration != null)
            _blocklist.Block(address, duration.Value, BlockSource.Manual, reason, value.Extend);
          else
            _blocklist.BlockPermanently(address, BlockSource.Manual, reason, value.Extend);
        }

        // never lock the caller out of the management api (an ipv6 block covers the /64, a network all of it)
        if (_blocklist.IsBlocked(HttpContext.Connection.RemoteIpAddress))
        {
          if (rangePrefix != null)
            _blocklist.RemoveRuntimeRange(address, rangePrefix.Value);
          else
            _blocklist.RemoveRuntimeBlock(address);
          return GenerateErrorBadRequest("address", $"{blocked} covers the address this request comes from");
        }

        var dropped = 0;
        foreach (var request in _traffic.OpenRequests())
        {
          if (_blocklist.IsBlocked(request.RemoteIp) && request.Abort())
            dropped++;
        }
        Console.WriteLine($"BLOCKED-IP:  {blocked} by {HttpContext.Connection.RemoteIpAddress}, {(value.Minutes > 0 ? $"{value.Minutes} minutes" : "until restart")}, {dropped} open request(s) dropped");

        return Ok(new ApiBlockResult() { Address = blocked, Blocked = true, DroppedRequests = dropped });
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    // DELETE: api/v1/traffic/block?address=
    /// <summary>
    /// Removes a block made by hand or by the server itself; an address on a blocklist feed stays blocked.
    /// </summary>
    [HttpDelete("block", Name = RouteNames.TrafficUnblock)]
    [ProducesResponseType(typeof(ApiBlockResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Unblock(string address)
    {
      var (success, user, error) = await GetUser(ApiUserRights.RoleFullAccess);
      if (!success)
        return error;
      try
      {
        // as the list writes it: an address, an ipv6 "prefix::/64" or a network "address/prefix"
        if (!TryParseBlockTarget(address, false, out var ip, out var rangePrefix, out var parseError))
          return GenerateErrorBadRequest("address", parseError);

        if (rangePrefix != null)
          _blocklist.RemoveRuntimeRange(ip, rangePrefix.Value);
        else
          _blocklist.RemoveRuntimeBlock(ip);
        Console.WriteLine($"UNBLOCKED-IP: {(address ?? "").Trim()} by {HttpContext.Connection.RemoteIpAddress}");

        return Ok(new ApiBlockResult() { Address = (address ?? "").Trim(), Blocked = _blocklist.IsBlocked(ip) });
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    /// <summary>
    /// Reads what to block or unblock: an ip address, or a network as "address/prefix". A range
    /// prefix comes back for a network; without one it is a single address (ipv6: its /64, so
    /// "/64" and "/32" on ipv4 are single addresses too). With subnet an address without a
    /// prefix means its /24 (ipv4) or /48 (ipv6).
    /// </summary>
    private static bool TryParseBlockTarget(string text, bool subnet, out IPAddress address, out int? rangePrefix, out string error)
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

      var ipv4 = address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork;
      if (!ipv4 && address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6)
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

    private static ApiRequestEntity ToWeb(TrafficRequestState request)
    {
      return new ApiRequestEntity()
      {
        Id = request.Id,
        WebsiteId = request.WebsiteId,
        RemoteIp = request.RemoteIp?.ToString() ?? "",
        Host = request.Host,
        Method = request.Method,
        Path = request.Path,
        Protocol = request.Protocol,
        Https = request.Https,
        WebSocket = request.WebSocket,
        StartedAt = request.StartedAt,
        BytesIn = Volatile.Read(ref request.BytesIn),
        BytesOut = Volatile.Read(ref request.BytesOut),
      };
    }

    private static ApiWebsiteEntity ToWeb(string websiteId, TrafficCounters counters)
    {
      return new ApiWebsiteEntity()
      {
        WebsiteId = websiteId,
        ActiveRequests = counters.ActiveRequests,
        TotalRequests = counters.TotalRequests,
        ActiveWebSockets = counters.ActiveWebSockets,
        TotalWebSockets = counters.TotalWebSockets,
        ActiveConnections = counters.ActiveConnections,
        TotalConnections = counters.TotalConnections,
        BytesIn = counters.BytesIn,
        BytesOut = counters.BytesOut,
      };
    }

  }
}
