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
  /// A request that stays open (websocket, event stream, large download) is checked again
  /// whenever the websites or acl lists change.
  /// </summary>
  public class WebsiteFilterMiddleware
  {
    private readonly RequestDelegate _next;
    private readonly WebsiteSelector _selector;

    public WebsiteFilterMiddleware(RequestDelegate next, WebsiteSelector selector)
    {
      _next = next;
      _selector = selector;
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
          // from here on the request is re-checked on every reload, see WebsiteSelector.Reload.
          // A reload that ran since this request picked its website has not seen it yet, so
          // check it against the new state here.
          var state = TrafficStats.GetRequestState(context);
          if (state != null)
          {
            state.MarkFilterPassed();
            if (website.Replaced && !_selector.IsStillAllowed(state))
            {
              Console.WriteLine($"DROPPED:     {context.Request.Host.Host} ${context.Connection.RemoteIpAddress}");
              context.Abort();
              return Task.CompletedTask;
            }
          }
          return _next(context);
      }
    }
  }
}
