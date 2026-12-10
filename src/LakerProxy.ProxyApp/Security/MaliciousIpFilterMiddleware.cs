using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lakerfield.Runtime;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace LakerProxy.ProxyApp.Security;

public sealed class MaliciousIpFilterMiddleware
{
  private readonly RequestDelegate _next;
  private readonly MaliciousIpBlocklist _blocklist;
  private readonly MaliciousIpFilterOptions _options;

  public MaliciousIpFilterMiddleware(
    RequestDelegate next,
    MaliciousIpBlocklist blocklist,
    IOptions<MaliciousIpFilterOptions> options)
  {
    _next = next;
    _blocklist = blocklist;
    _options = options.Value;
  }

  public async Task InvokeAsync(HttpContext context)
  {
    var remoteIpAddress = context.Connection.RemoteIpAddress;

    if (_blocklist.IsBlocked(remoteIpAddress, BlockedHit.Request))
    {
      // no exception for http-01 validation: an address is not on the blocklist for nothing
      // and the certificate authority validates from several addresses. It is logged though,
      // so a validation that fails because of it can be explained.
      if (Yarp.AcmeHandlerExtensionsExtensions.IsAcmeChallengeRequest(context))
        await LogBlockedAcmeRequest(context);

      context.Response.StatusCode = _options.BlockedStatusCode;
      context.Response.ContentLength = 0;
      return;
    }

    await _next(context);
  }

  // only while a validation of the proxy is pending for the hostname, to keep scanner noise out
  private static async Task LogBlockedAcmeRequest(HttpContext context)
  {
    try
    {
      var selector = context.RequestServices.GetService<Yarp.WebsiteSelector>();
      var services = context.RequestServices.GetService<AppServices>();
      if (selector == null || services == null)
        return;
      if (Yarp.WebsiteContextExtensions.GetWebsiteContext(selector, context)?.AcmeValidation == null)
        return;

      var ip = context.Connection.RemoteIpAddress?.ToString().Replace("::ffff:", "");
      var log = services.AcmeLog().New(context.Request.Host.Host, "V", $"http-01 validation request from {ip} => refused, the address is on the ip blocklist");
      await services.AcmeLog().Insert(log);
    }
    catch (Exception exception)
    {
      Console.WriteLine(exception);
    }
  }
}

public sealed class MaliciousIpFilterOptions
{
  public int BlockedStatusCode { get; set; } =
    StatusCodes.Status403Forbidden;

  public TimeSpan RuntimeCleanupInterval { get; set; } =
    TimeSpan.FromMinutes(1);

  /// <summary>
  /// Urls of external ip blocklist feeds (dshield block.txt format or plain
  /// ip/cidr lines). Empty disables the feed refresh.
  /// </summary>
  public List<string> BlocklistFeedUrls { get; } = new();

  /// <summary>
  /// ip/cidr entries that are never blocked, regardless of feed content or
  /// runtime (auth failure) blocks. Invalid entries fail at startup.
  /// </summary>
  public List<string> AllowList { get; } = new();

  public TimeSpan BlocklistFeedRefreshInterval { get; set; } =
    TimeSpan.FromHours(1);
}
