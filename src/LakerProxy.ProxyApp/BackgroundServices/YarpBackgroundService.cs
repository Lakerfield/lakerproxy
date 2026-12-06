using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Net.Http;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lakerfield;
using Lakerfield.Reactive;
using Lakerfield.Runtime;
using LakerProxy.Models;
using LakerProxy.ProxyApp.Yarp;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.Forwarder;
using Yarp.ReverseProxy.Transforms;

namespace LakerProxy.ProxyApp.BackgroundServices
{
  using CurrentService = YarpBackgroundService;

  public class YarpBackgroundService : BackgroundService
  {
    private readonly AppServices _services;
    private readonly WebsiteSelector _websiteSelector;
    private readonly LetsEncryptTrigger _letsEncryptTrigger;
    private readonly Providers.SuperAwesomeFileProvider _staticSiteFiles;
    private readonly InMemoryConfigProvider _proxyConfigProvider;
    private readonly ILogger<CurrentService> _logger;

    public YarpBackgroundService(
      AppServices services,
      WebsiteSelector websiteSelector,
      IProxyConfigProvider proxyConfigProvider,
      LetsEncryptTrigger letsEncryptTrigger,
      Providers.SuperAwesomeFileProvider staticSiteFiles,
      ILogger<CurrentService> logger)
    {
      _services = services;
      _websiteSelector = websiteSelector;
      _letsEncryptTrigger = letsEncryptTrigger;
      _staticSiteFiles = staticSiteFiles;
      _proxyConfigProvider = (proxyConfigProvider as InMemoryConfigProvider) ?? throw new ArgumentOutOfRangeException(nameof(proxyConfigProvider));
      _logger = logger;

    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
      _logger.LogDebug($"{nameof(CurrentService)} is starting.");

      _logger.LogDebug($"{nameof(CurrentService)} is started.");
      try
      {
        // each collection stream folds into a snapshot (entities + live flag); the proxy config is
        // rebuilt from the latest pair once both are live. SubscribeAsync runs the handlers one
        // after another, so no further locking is needed.
        var websites = _services.Website().ObserveAll()
          .Scan(Snapshot<Website>.Empty, (snapshot, notification) => snapshot.Apply(notification, w => w.Kind != WebsiteKind.Offline))
          .DistinctUntilChanged();
        var aclLists = _services.AclList().ObserveAll()
          .Scan(Snapshot<AclList>.Empty, (snapshot, notification) => snapshot.Apply(notification))
          .DistinctUntilChanged();

        using (var subscription = websites
          .CombineLatest(aclLists, (w, a) => (websites: w, aclLists: a))
          .Where(pair => pair.websites.Live && pair.aclLists.Live)
          .SubscribeAsync(async pair =>
          {
            var aclListsByName = pair.aclLists.Items.Values
              .GroupBy(l => l.Name, StringComparer.Ordinal)
              .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

            UpdateProxy(pair.websites.Items);
            _websiteSelector.Reload(pair.websites.Items, aclListsByName);
            _staticSiteFiles.Retain(pair.websites.Items.Values.Select(w => w.WebsiteData));
            _letsEncryptTrigger.Trigger();
          },
          exception =>
          {
            Console.WriteLine($"Error: {exception.Message}");
          },
          () => { },
          TaskPoolScheduler.Default))
        {
          await stoppingToken;
          _logger.LogDebug($"{nameof(CurrentService)} is stopping.");
        }
      }
      catch (Exception e)
      {
        Console.WriteLine(e);
        _logger.LogError($"{nameof(CurrentService)} failed: {e.Message}.");
      }
      _logger.LogDebug($"{nameof(CurrentService)} is stopped.");
    }

    /// <summary>
    /// The state of one observed collection: its entities by id and whether the initial load
    /// is complete. Unchanged notifications (meta data) return the same instance, so
    /// DistinctUntilChanged filters them out before the proxy config is rebuilt.
    /// </summary>
    private sealed record Snapshot<T>(ImmutableDictionary<ShortGuid, T> Items, bool Live) where T : IId
    {
      public static readonly Snapshot<T> Empty = new(ImmutableDictionary<ShortGuid, T>.Empty, false);

      public Snapshot<T> Apply(DataNotification<T> notification, Func<T, bool> include = null)
      {
        switch (notification)
        {
          case DataReset<T>:
            return Empty;

          case DeleteData<T> delete:
            return Items.ContainsKey(delete.Id) ? this with { Items = Items.Remove(delete.Id) } : this;

          case DeleteDataById<T> delete:
            return Items.ContainsKey(delete.Id) ? this with { Items = Items.Remove(delete.Id) } : this;

          case DataChange<T> change:
            return include == null || include(change.Entity)
              ? this with { Items = Items.SetItem(change.Id, change.Entity) }
              : Items.ContainsKey(change.Id) ? this with { Items = Items.Remove(change.Id) } : this;

          case DataLive<T>:
            return Live ? this : this with { Live = true };

          default:
            return this;
        }
      }
    }

    private void UpdateProxy(ImmutableDictionary<ShortGuid, Website> websites)
    {
      var routes = new List<RouteConfig>();
      var clusters = new List<ClusterConfig>();

      foreach (var website in websites.Values)
      {
        switch (website.Kind)
        {
          case WebsiteKind.Forward:
          case WebsiteKind.ForwardWithOriginalHostHeader:
            break;

          case WebsiteKind.Redirect:
            break;
          
          case WebsiteKind.NotFound:
            break;
          
          case WebsiteKind.StaticSite:
            break;

          case WebsiteKind.Info:
            break;

          default:
          case WebsiteKind.Offline:
            continue;
        }

        if (string.IsNullOrWhiteSpace(website.Destination))
          continue;

        var hosts = new List<string>();
        switch (website.Scope)
        {
          case CertificateScope.None:
          case CertificateScope.SingleDomain:
          case CertificateScope.WildcardWithApex:
          case CertificateScope.DomainWithWww:
            hosts.Add(website.Hostname);
            break;
        }
        switch (website.Scope)
        {
          case CertificateScope.Wildcard:
          case CertificateScope.WildcardWithApex:
            hosts.Add($"*.{website.Hostname}");
            break;
          case CertificateScope.DomainWithWww:
            hosts.Add($"www.{website.Hostname}");
            break;
        }

        routes.Add(TransformConfig(website, new RouteConfig()
        {
          RouteId = $"route-{website.Id}",
          ClusterId = $"cluster-{website.Id}",
          Match = new RouteMatch
          {
            Hosts = hosts,
            Path = "{**catch-all}"
          }
        }));

        clusters.Add(new ClusterConfig()
        {
          ClusterId = $"cluster-{website.Id}",
          HttpRequest = GetHttpRequestConfig(website.DestinationProtocol),
          HttpClient = GetHttpClientConfig(website.DestinationProtocol, website.DestinationAcceptAnyCertificate),
          Destinations = new Dictionary<string, DestinationConfig>(StringComparer.OrdinalIgnoreCase)
          {
            { $"destination-{website.Id}", new DestinationConfig() { Address = website.Destination } }
          }
        });

      }

      _proxyConfigProvider.Update(routes, clusters);

      RouteConfig TransformConfig(Website website, RouteConfig config)
      {
        switch (website.Kind)
        {
          case WebsiteKind.ForwardWithOriginalHostHeader:
            return config.WithTransformUseOriginalHostHeader(useOriginal: true);

          default:
            return config;
        }
      }

      HttpClientConfig? GetHttpClientConfig(DestinationProtocol protocol, bool acceptAnyCertificate)
      {
        switch (protocol)
        {
          case DestinationProtocol.Http2:
          case DestinationProtocol.Http3:
            return new()
            {
              DangerousAcceptAnyServerCertificate = acceptAnyCertificate,
              EnableMultipleHttp2Connections = true,
            };

          default:
          case DestinationProtocol.Default:
            return acceptAnyCertificate
              ? new() { DangerousAcceptAnyServerCertificate = true }
              : null;
        }
      }

      ForwarderRequestConfig? GetHttpRequestConfig(DestinationProtocol protocol)
      {
        switch (protocol)
        {
          case DestinationProtocol.Http2:
            return  new()
            {
              ActivityTimeout = TimeSpan.FromHours(2),
              Version = new Version(2, 0),
              VersionPolicy = HttpVersionPolicy.RequestVersionExact,
            };

          case DestinationProtocol.Http3:
            return new()
            {
              ActivityTimeout = TimeSpan.FromHours(2),
              Version = new Version(3, 0),
              VersionPolicy = HttpVersionPolicy.RequestVersionExact,
            };

          case DestinationProtocol.Http10:
            return new()
            {
              Version = new Version(1, 0),
              VersionPolicy = HttpVersionPolicy.RequestVersionExact,
            };

          case DestinationProtocol.Http11:
            return  new()
            {
              Version = new Version(1, 1),
              VersionPolicy = HttpVersionPolicy.RequestVersionExact,
            };

          default:
          case DestinationProtocol.Default:
            return null;
        }

      }
    }

  }
}
