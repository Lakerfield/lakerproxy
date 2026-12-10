using System;
using System.Linq;
using Lakerfield.Runtime;
using LakerProxy.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace LakerProxy.ProxyApp.Yarp
{
  public static class AcmeHandlerExtensionsExtensions
  {

    /// <summary>
    /// True for a http-01 validation request. The acme handler answers it when the token is a
    /// challenge of the proxy itself; any other token goes on to the website, so a server
    /// behind the proxy can validate a certificate of its own. A blocked address is refused by
    /// the ip filter like any other request; that filter logs it to the acme log.
    /// </summary>
    public static bool IsAcmeChallengeRequest(HttpContext context)
    {
      return !context.Request.IsHttps
        && context.Request.Path.StartsWithSegments(@"/.well-known/acme-challenge");
    }

    public static IApplicationBuilder UseAcmeServerCertificate(this IApplicationBuilder app)
    {
      var serverCertificateProvider = app.ApplicationServices.GetService<WebsiteSelector>();
      if (serverCertificateProvider == null)
        throw new InvalidOperationException("Unable to find the required services. Please add 'IServiceCollection.AddAcmeServerCertificate' inside 'ConfigureServices(...)' in the application startup code.");

      app.Use(async (context, next) =>
      {
        if (!IsAcmeChallengeRequest(context))
        {
          await next(context);
          return;
        }

        var requestedToken = context.Request.Path.ToString().Replace("/.well-known/acme-challenge/", "");
        var website = context.GetWebsite();
        var challenge = website?.AcmeValidation?.Validate(requestedToken);
        var known = !string.IsNullOrWhiteSpace(challenge);

        // log incoming http-01 validation requests to the acme log, but only
        // while a validation is pending to keep scanner noise out
        if (website?.AcmeValidation != null)
        {
          var services = context.RequestServices.GetService<AppServices>();
          if (services != null)
          {
            var ip = context.Connection.RemoteIpAddress?.ToString().Replace("::ffff:", "");
            var outcome = known ? "ok" : "unknown token, passed on to the website";
            var log = services.AcmeLog().New(context.Request.Host.Host, "V", $"http-01 validation request for token '{requestedToken}' from {ip} => {outcome}");
            await services.AcmeLog().Insert(log);
          }
        }

        if (known)
        {
          // RFC 8555 8.3: the ACME server ignores Content-Type, so none is sent
          await context.Response.CompleteWithTextAsync(challenge, contentType: null);
          return;
        }

        // not a challenge of the proxy: the website handles it like any other request (acl
        // filter, https redirect, backend), so a server behind the proxy can validate its own
        await next(context);
      });

      return app;
    }

    public static Website.CertificateData? GetActiveCertificate(this Website website)
    {
      var now = DateTime.Now;

      var certificate = website.Certificates
        .Where(c => c.State == CertificateStates.Active)
        .Where(c => c.ValidFrom < now)
        .OrderByDescending(c => c.ValidTill)
        .FirstOrDefault();

      if (certificate == null)
        return website.Certificates.FirstOrDefault();

      return certificate;
    }

    public static bool IsValid(this Website.CertificateData certificateData)
    {
      if (certificateData.State != CertificateStates.Active)
        return false;

      if (string.IsNullOrWhiteSpace(certificateData.Certificate)
          && certificateData.CertificatePfx != null 
          && certificateData.CertificatePfx.Length == 0)
        return false;

      return true;
    }

  }
}
