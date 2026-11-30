using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Yarp.ReverseProxy.Forwarder;

namespace LakerProxy.ProxyApp.Yarp
{
  public static class ForwarderErrorLogging
  {
    /// <summary>
    /// Logs a proxy failure as a single line (hostname, destination, error, exception
    /// message) instead of YARP's warning with the full stack trace. YARP's own
    /// HttpForwarder category is raised to Error in appsettings.json for that reason.
    /// </summary>
    public static IApplicationBuilder UseForwarderErrorLog(this IApplicationBuilder app)
    {
      var logger = app.ApplicationServices.GetRequiredService<ILoggerFactory>().CreateLogger("LakerProxy.Proxy");

      return app.Use(async (context, next) =>
      {
        await next();

        var error = context.Features.Get<IForwarderErrorFeature>();
        if (error == null)
          return;

        var website = context.GetWebsite();
        var destination = website?.Website.Destination ?? "";
        var message = error.Exception?.Message ?? "";

        // cancellations come from the client side and are not a proxy problem
        var level = error.Error switch
        {
          ForwarderError.RequestCanceled or
          ForwarderError.RequestBodyCanceled or
          ForwarderError.ResponseBodyCanceled or
          ForwarderError.UpgradeRequestCanceled or
          ForwarderError.UpgradeResponseCanceled => LogLevel.Debug,
          _ => LogLevel.Warning,
        };

        logger.Log(level, "proxy {Host}{Path} -> {Destination} failed: {Error} {Message}", context.Request.Host.Host, context.Request.Path.Value, destination, error.Error, message);
      });
    }
  }
}
