using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Yarp.ReverseProxy.Configuration;
using Lakerfield.Acme;
using Lakerfield.Runtime;
using Lakerfield.Settings;
using LakerProxy.Settings;
using LakerProxy.ProxyApp.Providers;
using LakerProxy.ProxyApp.Routing.Constraints;
using LakerProxy.ProxyApp.Security;
using LakerProxy.ProxyApp.Yarp;
using Yarp.Telemetry.Consumption;

namespace LakerProxy.ProxyApp
{
  public class Startup
  {
    // This method gets called by the runtime. Use this method to add services to the container.
    // For more information on how to configure your application, visit https://go.microsoft.com/fwlink/?LinkID=398940
    public void ConfigureServices(IServiceCollection services)
    {
      var settings = Program.Runtime.Services.Settings().LakerProxy();

      //var routes = new[]
      //{
      //  new RouteConfig()
      //  {
      //    RouteId = "route1",
      //    ClusterId = "cluster1",
      //    Match = new RouteMatch
      //    {
      //      Hosts = new []{ "api.lakerfield.net"},
      //      Path = "{**catch-all}"
      //    }
      //  }
      //};
      //var clusters = new[]
      //{
      //  new ClusterConfig()
      //  {
      //    ClusterId = "cluster1",
      //    Destinations = new Dictionary<string, DestinationConfig>(StringComparer.OrdinalIgnoreCase)
      //    {
      //      { "destination1", new DestinationConfig() { Address = "https://lakerfield.net" } }
      //    }
      //  }
      //};

      services.AddReverseProxy()
        //.LoadFromMemory(routes, clusters);
        .LoadFromMemory(Array.Empty<RouteConfig>(), Array.Empty<ClusterConfig>());

      services.AddRouting(options =>
      {
        options.ConstraintMap["shortguid"] = typeof(ShortGuidRouteContraint);
      });

      services.AddControllers()
        .ConfigureApiBehaviorOptions(options =>
        {
          //options.SuppressConsumesConstraintForFormFileParameters = true;
          //options.SuppressInferBindingSourcesForParameters = true;
          //options.SuppressModelStateInvalidFilter = true;
          //options.SuppressMapClientErrors = true;
          //options.ClientErrorMapping[404].Link = "https://httpstatuses.com/404";
        })
        .AddJsonOptions(options => {
          options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
          //options.JsonSerializerOptions.IgnoreNullValues = true;
        });

#if DEBUG
      services.AddSwaggerGen(c =>
      {
        // Your custom configuration
        c.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo
        {
          Title = "LakerProxy API",
          Version = "v1",
          Contact = new Microsoft.OpenApi.Models.OpenApiContact()
          {
            Name = "Michael Lakerveld",
            Url = new Uri("https://lakerfield.net/"),
          }
          //TermsOfService = ""
        });

        //c.DescribeAllEnumsAsStrings();

        // if you're using the SecurityRequirementsOperationFilter, you also need to tell Swashbuckle you're using OAuth2
        c.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.Models.OpenApiSecurityScheme
        {
          Description = "Standard Authorization header using the Bearer scheme. Example: \"Bearer {token}\"",
          In = Microsoft.OpenApi.Models.ParameterLocation.Header,
          Name = "Authorization",
          Type = Microsoft.OpenApi.Models.SecuritySchemeType.ApiKey
        });

        c.AddSecurityRequirement(new Microsoft.OpenApi.Models.OpenApiSecurityRequirement()
        {
          {
            new Microsoft.OpenApi.Models.OpenApiSecurityScheme
            {
              Reference = new Microsoft.OpenApi.Models.OpenApiReference
              {
                Id = "Bearer", //The name of the previously defined security scheme.
                Type = Microsoft.OpenApi.Models.ReferenceType.SecurityScheme
              }
            },
            new List<string>()
          }
        });

        c.OperationFilter<SwaggerLimitContentTypeFilter>();
        c.OperationFilter<SwaggerSetObsoleteFilter>();
      });
#endif

      services.AddMaliciousIpFilter(options =>
      {
        options.BlockedStatusCode = StatusCodes.Status403Forbidden;
        options.RuntimeCleanupInterval = TimeSpan.FromMinutes(1);

        options.BlocklistFeedUrls.AddRange(settings.BlocklistFeeds);
        options.BlocklistFeedRefreshInterval = TimeSpan.FromMinutes(settings.BlocklistRefreshMinutes);
        options.AllowList.AddRange(settings.BlocklistAllowList);
      });

      services.AddAuthFailureTracking(options =>
      {
        options.MaxFailures = 3;
        options.FailureWindow = TimeSpan.FromMinutes(5);
        options.BlockDuration = TimeSpan.FromMinutes(65);
      });

      services.AddHttpContextAccessor();
      services.AddSingleton<SuperAwesomeFileProvider>();

      // bytes in/out per website for the traffic counters (TrafficStats itself is
      // registered next to the WebsiteSelector, the TLS callback counts connections there)
      services.AddTelemetryConsumer<TrafficTelemetryConsumer>();

      services.AddSingleton<BackgroundServices.LetsEncryptTrigger>();
      if (Program.Server.Services.HasFlag(ServerServices.Proxy))
        services.AddHostedService<BackgroundServices.YarpBackgroundService>();
      if (Program.Server.Services.HasFlag(ServerServices.LetsEncrypt) && !string.IsNullOrWhiteSpace(Program.Server.AcmeChallengeZone))
      {
        services.AddHostedService<BackgroundServices.LetsEncryptBackgroundService>();
        services.AddAcmeDnsServer(options =>
        {
          options.ZoneName = Program.Server.AcmeChallengeZone;
        });
        // log incoming dns-01 validation queries to the acme log
        services.AddOptions<AcmeDnsServerOptions>()
          .PostConfigure<AppServices>((options, appServices) =>
          {
            options.OnTxtQuery = (qname, remoteEndPoint, found) =>
            {
              var log = appServices.AcmeLog().New(qname, "V", $"dns-01 TXT query from {remoteEndPoint.Address} => {(found ? "ok" : "not found")}");
              _ = appServices.AcmeLog().Insert(log);
            };
          });
      }
    }

    /// <summary>
    /// One line with what this server runs with, plus warnings for the server document
    /// states that silently disable a feature (seen after upgrading an old database).
    /// </summary>
    private static void LogServerConfiguration(ILogger logger)
    {
      var server = Program.Server;
      logger.LogInformation("server {Name}: hostname={Hostname} services={Services} acme-zone={AcmeChallengeZone}", server.Name, server.Hostname, server.Services, server.AcmeChallengeZone ?? "");

      if (server.Services == ServerServices.None)
        logger.LogWarning("server {Name} has no services enabled: neither the proxy nor the certificate renewal runs. Enable them in the manager's Servers tab and restart.", server.Name);

      if (server.Services.HasFlag(ServerServices.LetsEncrypt) && string.IsNullOrWhiteSpace(server.AcmeChallengeZone))
        logger.LogWarning("server {Name} has the LetsEncrypt service enabled but no AcmeChallengeZone: certificate renewal is NOT running. Set the zone (for example acme.{Hostname}) in the manager's Servers tab and restart.", server.Name, server.Hostname);

      if (server.CertificateRenewalPaused)
        logger.LogWarning("server {Name} has automatic certificate renewal paused: only websites with 'force renew' are renewed. Uncheck it in the manager's Servers tab when the migration is done.", server.Name);
    }

    // This method gets called by the runtime. Use this method to configure the HTTP request pipeline.
    public void Configure(IApplicationBuilder app, IWebHostEnvironment env, ILogger<Startup> logger)
    {
      LogServerConfiguration(logger);

      if (env.IsDevelopment())
      {
        app.UseDeveloperExceptionPage();
      }

      app.UseMaliciousIpFilter();
      app.UseMiddleware<SuspiciousRequestMiddleware>();

      app.UseWebsiteSelector();

      app.UseMaxRequestBodySize();

      app.UseWebsiteUpload();

      // Static-site branch: UseStaticFiles is middleware and cannot be called per
      // request, so build a sub-pipeline once and hand its RequestDelegate to
      // MapWebsiteKind.
      var staticSiteFiles = app.ApplicationServices.GetRequiredService<SuperAwesomeFileProvider>();
      var staticSiteApp = app.New();
      staticSiteApp.UseStaticSiteDefaultDocument(staticSiteFiles);
      staticSiteApp.UseStaticFiles(new StaticFileOptions()
      {
        FileProvider = staticSiteFiles,
        ServeUnknownFileTypes = true,
        HttpsCompression = HttpsCompressionMode.DoNotCompress,
      });
      staticSiteApp.RunStaticSiteNotFound(staticSiteFiles);
      var staticSiteBranch = staticSiteApp.Build();

      // Not-found branch
      RequestDelegate notFound = async context =>
      {
        context.Response.StatusCode = 404;
#if DEBUG
        await context.Response.CompleteWithTextAsync($"404 - Proxy server alive. No upstream configured. Timestamp={DateTime.Now:O}; Host={Environment.MachineName}; GitHash={EnvironmentHelper.GitHash}");
#else
        await context.Response.CompleteWithTextAsync($"404 - Proxy server alive. No upstream configured. Timestamp={DateTime.Now:O}; Host={Environment.MachineName}");
#endif
      };

      // Proxy-api branch: the management api (the controllers) lives in its own sub-pipeline
      // with its own router, so it only answers on a website of kind ProxyApi. Mapped next to
      // the reverse proxy the controller routes would match on every forwarded hostname and
      // win from YARP's catch-all route.
      var proxyApiApp = app.New();
      proxyApiApp.UseRouting();
      proxyApiApp.UseEndpoints(endpoints =>
      {
        endpoints.MapControllers();
      });
#if DEBUG
      proxyApiApp.UseSwagger();
      proxyApiApp.UseSwaggerUI(c =>
      {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "LakerProxy-API-v1");
      });
#endif
      proxyApiApp.Run(notFound);
      var proxyApiBranch = proxyApiApp.Build();

      app.MapWebsiteKind(

        (WebsiteKind.StaticSite, staticSiteBranch),

        (WebsiteKind.ProxyApi, proxyApiBranch),

        (WebsiteKind.Redirect, async (context) => {
          var website = context.GetWebsite();
          if (string.IsNullOrWhiteSpace(website.Website.Destination))
            return;
          context.Response.Redirect(website.Website.Destination, false);
        }),

        (WebsiteKind.RedirectPermanent, async (context) => {
            var website = context.GetWebsite();
            if (string.IsNullOrWhiteSpace(website.Website.Destination))
              return;
            context.Response.Redirect(website.Website.Destination, true);
          }
        ),

        (WebsiteKind.FilterRedirect, async (context) => {
            var website = context.GetWebsite();
            if (!string.IsNullOrWhiteSpace(website?.Website.FilterDestination))
              context.Response.Redirect(website.Website.FilterDestination, false);
            else
              context.Response.StatusCode = 404;
          }
        ),

        (WebsiteKind.NotFound, async (context) => {
            context.Response.StatusCode = 404;
            await context.Response.CompleteWithTextAsync("404 - The requested page or endpoint could not be found.");
          }),

        (WebsiteKind.Offline, async (context) => {
            context.Response.StatusCode = 404;
            await context.Response.CompleteWithTextAsync("404 - The requested page or endpoint could not be found.");
          }),

        (WebsiteKind.Info, async (context) => {
            await context.Response.CompleteWithTextAsync($"{context.Connection?.RemoteIpAddress?.ToString().Replace("::ffff:", "")}");
          }),

        (WebsiteKind.InfoExtended, async (context) => {
            await context.Response.CompleteWithTextAsync($"Hello {context.Connection?.RemoteIpAddress?.ToString().Replace("::ffff:", "")} the proxy server is alive. Timestamp={DateTime.Now:O}; Host={Environment.MachineName}; GitHash={EnvironmentHelper.GitHash}");
          })
      );

      //app.UseRejectWebsocketOverHttp2WhileUnsupported();

      app.UseForwarderErrorLog();

      app.UseRouting();

      app.UseEndpoints(endpoints =>
      {
        endpoints.MapReverseProxy();
      });

      app.Run(notFound);

    }
  }
}
