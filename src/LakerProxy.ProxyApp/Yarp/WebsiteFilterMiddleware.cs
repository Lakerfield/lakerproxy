using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace LakerProxy.ProxyApp.Yarp
{
  public enum FilterResult
  {
    Allow,
    Block,
    Redirect,
  }

  public static class WebsiteFilterMiddlewareExtensions
  {
    public static IApplicationBuilder UseWebsiteFilter(this IApplicationBuilder app)
    {
      return app.UseMiddleware<WebsiteFilterMiddleware>();
    }
  }

  /// <summary>
  /// Enforces the website acl filter on every request, for the website the request is routed
  /// to (Host header). The check on the tls handshake alone is not enough: it runs once per
  /// connection, so a connection opened before a filter change keeps working, it looks at the
  /// SNI hostname while routing follows the Host header, and port 80 has no handshake at all.
  /// </summary>
  public class WebsiteFilterMiddleware
  {
    private readonly RequestDelegate _next;

    public WebsiteFilterMiddleware(RequestDelegate next)
    {
      _next = next;
    }

    public Task Invoke(HttpContext context)
    {
      var website = context.GetWebsite();
      if (website == null)
        return _next(context);

      switch (website.EvaluateFilter(context.Connection.RemoteIpAddress))
      {
        case FilterResult.Block:
          Console.WriteLine($"BLOCKED-REQ: {context.Request.Host.Host} ${context.Connection.RemoteIpAddress}");
          // same outcome as a refused handshake: drop the connection without a response
          context.Abort();
          return Task.CompletedTask;

        case FilterResult.Redirect:
          Console.WriteLine($"REDIRECTED:  {context.Request.Host.Host} ${context.Connection.RemoteIpAddress}");
          if (!string.IsNullOrWhiteSpace(website.Website.FilterDestination))
            context.Response.Redirect(website.Website.FilterDestination, false);
          else
            context.Response.StatusCode = 404;
          return Task.CompletedTask;

        default:
          return _next(context);
      }
    }
  }
}
