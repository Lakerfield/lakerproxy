using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace LakerProxy.ProxyApp.Security;

public sealed class SuspiciousRequestMiddleware
{
  private readonly RequestDelegate _next;
  private readonly MaliciousIpBlocklist _blocklist;

  public SuspiciousRequestMiddleware(
    RequestDelegate next,
    MaliciousIpBlocklist blocklist)
  {
    _next = next;
    _blocklist = blocklist;
  }

  public async Task InvokeAsync(HttpContext context)
  {
    if (LooksMalicious(context))
    {
      var ip = context.Connection.RemoteIpAddress;

      if (ip is not null)
      {
        // the reason is what the list of blocked addresses shows: say which request did it
        // Host and path come from the sender: cut off, the block keeps this text in memory
        var reason = $"{context.Request.Method} {context.Request.Host.Host}{context.Request.Path}";
        if (reason.Length > 200)
          reason = reason.Substring(0, 200);
        _blocklist.Block(ip, TimeSpan.FromMinutes(30), BlockSource.SuspiciousRequest, reason);
      }

      context.Response.StatusCode = StatusCodes.Status403Forbidden;
      return;
    }

    await _next(context);
  }

  private static bool LooksMalicious(HttpContext context)
  {
    // Eigen detectielogica
    return false;
  }
}
