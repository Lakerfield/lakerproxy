extern alias IPNetwork2;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using Lakerfield;
using Lakerfield.Runtime;
using LakerProxy.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.DependencyInjection;

namespace LakerProxy.ProxyApp.Yarp
{
  public static class WebsiteContextExtensions
  {
    public static readonly object HttpContextKey = new object();
    public const string PfxPassword = "P@ssw0rd!";


    public static IWebHostBuilder AddWebsiteSelector(this IWebHostBuilder builder)
    {
      return builder.ConfigureServices(s => s
        .AddSingleton<TrafficStats>()
        .AddSingleton<WebsiteSelector>());
    }

    public static IApplicationBuilder UseWebsiteSelector(this IApplicationBuilder builder)
    {
      return builder
        .UseMiddleware<WebsiteContextSelectMiddleware>()
        .UseWebsiteTraffic()
        // after the website was found (it can opt out of scan rules) and counted (a scan
        // shows in the live requests), before anything answers the request
        .UseMiddleware<Security.SuspiciousRequestMiddleware>()
        .UseAcmeServerCertificate()
        // after the acme handler: http-01 validation requests must reach a filtered website
        .UseWebsiteFilter()
        .MapWhen(context =>
        {
          // DomainWithWww
          if (!context.Request.Host.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
            return false;

          var website = context.GetWebsite();
          if (website == null)
            return false;

          if (website.Website.Scope != CertificateScope.DomainWithWww)
            return false;

          return !string.Equals(context.Request.Host.Host, website.Hostname, StringComparison.OrdinalIgnoreCase);
        }, subApp =>
        {
          subApp.Run(context =>
          {
            var website = context.GetWebsite();
            var scheme = context.Request.IsHttps || website.ActiveCertificate != null ? "https" : "http";
            var request = context.Request;
            context.Response.Redirect($"{scheme}://{website.Hostname}{request.PathBase}{request.Path}{request.QueryString}", permanent: true);
            return Task.CompletedTask;
          });
        })
        .MapWhen(context =>
        {
          if (context.Request.IsHttps)
            return false;

          var website = context.GetWebsite();
          if (website == null)
            return false;

          if (website.Website.Scope == CertificateScope.None)
            return false;

          return website.ActiveCertificate != null;
        }, subApp =>
        {
          subApp.UseHttpsRedirection();
        });
    }



    public static WebsiteWithCertificate GetWebsiteContext(this WebsiteSelector provider, HttpContext context)
    {
      return provider.GetByHostname(context.Request.Host.Host.ToLower().Trim());
    }



    public static WebsiteWithCertificate? GetWebsite(this HttpContext context)
    {
      if (context.Items.TryGetValue(HttpContextKey, out var website))
        return website as WebsiteWithCertificate;
      return default;
    }

    public static void SetWebsite(this HttpContext context, WebsiteWithCertificate website)
    {
      context.Items[HttpContextKey] = website;
    }


  }

  public class WebsiteContextSelectMiddleware
  {
    private readonly RequestDelegate _next;
    private readonly WebsiteSelector _provider;

    public WebsiteContextSelectMiddleware(RequestDelegate next, WebsiteSelector provider)
    {
      _next = next;
      _provider = provider;
    }

    public Task Invoke(HttpContext context)
    {
      context.SetWebsite(_provider.GetWebsiteContext(context));

      return _next.Invoke(context);
    }

  }

  public class WebsiteWithCertificate
  {
    public string Hostname { get; }
    public Website Website { get; }
    public AcmeValidation? AcmeValidation { get; set; }
    public X509Certificate2? ActiveCertificate { get; }
    public SslStreamCertificateContext? CertificateContext { get; set; }

    private volatile bool _replaced;

    /// <summary>
    /// True once a reload has put a newer instance (or nothing) in place of this one.
    /// </summary>
    public bool Replaced
    {
      get { return _replaced; }
      set { _replaced = value; }
    }

    public FilterKind Filter { get; set; }

    /// <summary>The scan rules this website opted out of; null: none</summary>
    public IReadOnlySet<ShortGuid>? ScanRulesSkipped { get; }
    public IPNetwork2::System.Net.IPNetwork2[] FilterAcl { get; set; } = Array.Empty<IPNetwork2::System.Net.IPNetwork2>();

    public WebsiteWithCertificate(Website website, IReadOnlyDictionary<string, AclList> aclLists = null)
    {
      Hostname = website.Hostname;
      Website = website;
      Filter = website.Filter;
      if (website.ScanRulesSkipped.Count > 0)
        ScanRulesSkipped = new HashSet<ShortGuid>(website.ScanRulesSkipped);

      // "@name" entries come from the named acl lists; an unknown name or a bad entry
      // is skipped (and logged) instead of taking the whole website down
      var networks = new List<IPNetwork2::System.Net.IPNetwork2>();
      var entries = ApiExtensions.AclListExpander.Expand(website.FilterAcl, aclLists,
        name => Console.WriteLine($"ACL:         {website.Hostname} references unknown acl list '{AclLabel.Format(name)}'"));
      foreach (var entry in entries)
      {
        if (AclNetwork.TryParse(entry, out var network))
          networks.Add(network);
        else
          Console.WriteLine($"ACL:         {website.Hostname} has an invalid acl entry '{entry}'");
      }
      FilterAcl = networks.ToArray();

      var active = website.GetActiveCertificate();

      ActiveCertificate = default;
      if (active == null || !active.IsValid())
        return;

      try
      {
        //https://www.scottbrady91.com/C-Sharp/PEM-Loading-in-dotnet-core-and-dotnet
        if (active.Certificate.IsNotNullOrWhiteSpace())
        {
          ActiveCertificate = X509Certificate2.CreateFromPem(active.Certificate, active.CertificateKey);

          // https://github.com/dotnet/runtime/issues/23749
          // TODO: detect if running in WSL
          if (Environment.OSVersion.Platform == PlatformID.Win32NT)
            ActiveCertificate = new X509Certificate2(ActiveCertificate.Export(X509ContentType.Pkcs12));

          var fullChain = new X509Certificate2Collection();
          fullChain.ImportFromPem(active.Certificate);

          CertificateContext = SslStreamCertificateContext.Create(ActiveCertificate, fullChain, offline: true);
        }
        else if (active.CertificatePfx != null && active.CertificatePfx.Length > 0)
          ActiveCertificate = new X509Certificate2(active.CertificatePfx, WebsiteContextExtensions.PfxPassword);
      }
      catch (Exception e)
      {
        Console.WriteLine(e);
      }
    }

    /// <summary>
    /// What the acl filter of this website decides for a remote address. An unknown address
    /// never matches the acl, so it is refused by the allow filters.
    /// </summary>
    public FilterResult EvaluateFilter(IPAddress? ip)
    {
      if (Filter is not (FilterKind.AllowAcl or FilterKind.BlockAcl or FilterKind.AllowAclRedirect or FilterKind.BlockAclRedirect))
        return FilterResult.Allow;

      if (ip != null && ip.IsIPv4MappedToIPv6)
        ip = ip.MapToIPv4();

      var matched = ip != null && FilterAcl.Any(acl => acl.Contains(ip));
      switch (Filter)
      {
        case FilterKind.AllowAcl:
          return matched ? FilterResult.Allow : FilterResult.Block;
        case FilterKind.AllowAclRedirect:
          return matched ? FilterResult.Allow : FilterResult.Redirect;
        case FilterKind.BlockAcl:
          return matched ? FilterResult.Block : FilterResult.Allow;
        case FilterKind.BlockAclRedirect:
          return matched ? FilterResult.Redirect : FilterResult.Allow;
        default:
          return FilterResult.Allow;
      }
    }

  }


  public class WebsiteSelector : IDisposable
  {
    private readonly AppServices _services;
    private readonly TrafficStats _traffic;
    private readonly Security.MaliciousIpBlocklist _blocklist;

    private List<WebsiteWithCertificate> _allWebsites;
    private List<WebsiteWithCertificate> _wildcardWebsites;
    private Dictionary<string, WebsiteWithCertificate> _wwwWebsites;
    private ReaderWriterLockSlim _websitesLock;
    private TaskCompletionSource<bool> _websitesLoaded;

    public WebsiteSelector(AppServices services, TrafficStats traffic, Security.MaliciousIpBlocklist blocklist)
    {
      _services = services;
      _traffic = traffic;
      _blocklist = blocklist;
      _allWebsites = new List<WebsiteWithCertificate>();
      _wildcardWebsites = new List<WebsiteWithCertificate>();
      _wwwWebsites = new Dictionary<string, WebsiteWithCertificate>();
      _websitesLock = new ReaderWriterLockSlim();
      _websitesLoaded = new TaskCompletionSource<bool>();

    }

    public void Reload(ImmutableDictionary<ShortGuid, Website> websites, IReadOnlyDictionary<string, AclList> aclLists = null)
    {
      WebsiteWithCertificate[] replaced;
      try
      {
        _websitesLock.EnterWriteLock();

        replaced = _allWebsites.ToArray();
        _allWebsites.Clear();
        foreach (var website in websites.Values)
          _allWebsites.Add(new WebsiteWithCertificate(website, aclLists));

        _wildcardWebsites.Clear();
        _wildcardWebsites.AddRange(_allWebsites.Where(w => w.Website.Scope is CertificateScope.Wildcard or CertificateScope.WildcardWithApex));

        _wwwWebsites.Clear();
        foreach (var website in _allWebsites.Where(w => w.Website.Scope == CertificateScope.DomainWithWww))
          _wwwWebsites.TryAdd($"www.{website.Hostname}", website);
      }
      finally
      {
        _websitesLock.ExitWriteLock();
      }

      _websitesLoaded.TrySetResult(true);

      // requests that are still open were checked against the old state. Mark the old
      // instances first: a request that passes the filter from now on sees the mark and checks
      // itself (WebsiteFilterMiddleware), every earlier one is in the list below.
      foreach (var website in replaced)
        website.Replaced = true;
      Interlocked.MemoryBarrier();

      try
      {
        var byId = new Dictionary<ShortGuid, WebsiteWithCertificate>();
        foreach (var website in GetAll())
          byId[website.Website.Id] = website;

        foreach (var request in _traffic.OpenRequests())
        {
          if (!request.FilterPassed)
            continue;
          byId.TryGetValue(request.WebsiteId, out var current);
          if (IsStillAllowed(request, current))
            continue;
          if (request.Abort())
            Console.WriteLine($"DROPPED:     {request.Host} ${request.RemoteIp}");
        }
      }
      catch (Exception e)
      {
        Console.WriteLine(e);
      }
    }

    private WebsiteWithCertificate[] GetAll()
    {
      try
      {
        _websitesLock.EnterReadLock();

        return _allWebsites.ToArray();
      }
      finally
      {
        _websitesLock.ExitReadLock();
      }
    }

    /// <summary>
    /// Whether an open request may stay open: its website still exists (an offline website is
    /// not loaded, so it counts as gone) and the acl filter still allows the address.
    /// </summary>
    public bool IsStillAllowed(TrafficRequestState request)
    {
      return IsStillAllowed(request, GetByWebsiteId(request.WebsiteId));
    }

    private static bool IsStillAllowed(TrafficRequestState request, WebsiteWithCertificate? website)
    {
      return website != null && website.EvaluateFilter(request.RemoteIp) == FilterResult.Allow;
    }

    public WebsiteWithCertificate GetByWebsiteId(ShortGuid id)
    {
      try
      {
        _websitesLock.EnterReadLock();

        return _allWebsites.FirstOrDefault(w => w.Website.Id == id);
      }
      finally
      {
        _websitesLock.ExitReadLock();
      }
    }

    public WebsiteWithCertificate? GetByHostname(string hostname)
    {
      // hostnames are case-insensitive: the Host header and the SNI name both end up here
      hostname = (hostname ?? "").Trim().ToLowerInvariant();
      if (hostname.Length == 0)
        return null;

      try
      {
        _websitesLock.EnterReadLock();

        // a wildcard-only website does not cover its own apex (neither does its certificate)
        var direct = _allWebsites.FirstOrDefault(w => w.Hostname == hostname && w.Website.Scope is CertificateScope.None or CertificateScope.SingleDomain or CertificateScope.WildcardWithApex or CertificateScope.DomainWithWww);
        if (direct != null)
          return direct;

        if (_wwwWebsites.TryGetValue(hostname, out var www))
          return www;

        // a wildcard covers exactly one extra label: "a.example.com" but not "a.b.example.com"
        var wildcard = _wildcardWebsites.FirstOrDefault(w => hostname.EndsWith($".{w.Hostname}", StringComparison.Ordinal) && hostname.IndexOf('.') == hostname.Length - w.Hostname.Length - 1);
        if (wildcard != null)
          return wildcard;

        return null;
      }
      finally
      {
        _websitesLock.ExitReadLock();
      }
    }



    public async Task Save(WebsiteWithCertificate context, byte[] pfx, X509Certificate2 certificate, string pemCertificate, string pemKey)
    {
      var website = await _services.Website().GetById(context.Website.Id);

      // Add new certificate
      var newCertificate = new Website.CertificateData()
      {
        State = CertificateStates.Active,
        //CertificatePrivateKey = privateKey.ToPem(),
        //Certificate = certificateChain.Certificate.ToPem(),
        CertificatePfx = pfx,
        Certificate = pemCertificate,
        CertificateKey = pemKey,
        ValidFrom = certificate.NotBefore,
        ValidTill = certificate.NotAfter,
      };
      website.Certificates.Add(newCertificate);

      // Remove old certificates
      if (website.Certificates.Count > 3)
      {
        var activeCertificate = website.GetActiveCertificate();
        var certificatesToRemove = website.Certificates
          .Where(c => c != newCertificate)
          .Where(c => c != activeCertificate)
          .OrderByDescending(c => c.ValidTill)
          .Skip(2);

        foreach (var certificateToRemove in certificatesToRemove)
          website.Certificates.Remove(certificateToRemove);
      }

      website.ForceRenew = false;

      await _services.Website().Save(website, Context.Empty);
    }

    public X509Certificate2? SelectCertificate(ConnectionContext context, string sniHostname)
    {
      if (string.IsNullOrWhiteSpace(sniHostname))
        return null;

      var websiteContext = GetByHostname(sniHostname);
      return websiteContext?.ActiveCertificate;
    }

    public Func<SslServerAuthenticationOptions, SslServerAuthenticationOptions> ConfigureOptions { get; set; }

    public async ValueTask<SslServerAuthenticationOptions> SelectTlsAuthContext(TlsHandshakeCallbackContext context)
    {
      // an address on the ip blocklist gets no handshake at all: no certificate, no tls work.
      // Counted as a refused connection on the block that stopped it; requests on port 80 and
      // on connections that were already open are refused (and counted) by MaliciousIpFilterMiddleware.
      if (_blocklist.IsBlocked((context?.Connection?.RemoteEndPoint as IPEndPoint)?.Address, Security.BlockedHit.Connection))
        throw new AuthenticationException("Address is blocked");

      var sniHostname = context?.ClientHelloInfo.ServerName;
      if (string.IsNullOrWhiteSpace(sniHostname))
      {
        Console.WriteLine($"SKIP:        {context?.ClientHelloInfo.ServerName} ${context?.Connection?.RemoteEndPoint}");
        throw new AuthenticationException("SniHostname is missing");
      }

      var websiteContext = GetByHostname(sniHostname);

      // early refusal of a blocked address, before any certificate is handed out. The filter
      // itself is enforced per request by WebsiteFilterMiddleware (which also does the
      // redirect variants): a connection outlives filter changes and SNI is not the Host header.
      var remoteIp = (context.Connection?.RemoteEndPoint as IPEndPoint)?.Address;
      if (websiteContext != null && websiteContext.EvaluateFilter(remoteIp) == FilterResult.Block)
      {
        Console.WriteLine($"{(websiteContext.Filter == FilterKind.AllowAcl ? "DISALLOWED:  " : "BLOCKED:     ")}{context?.ClientHelloInfo.ServerName} ${context?.Connection?.RemoteEndPoint}");
        throw new AuthenticationException($"{sniHostname} blocked");
      }

      var certificateContext = websiteContext?.CertificateContext;

      if (certificateContext == null)
      {
        // no (valid) certificate for this hostname (e.g. a connection to the
        // bare ip): end the handshake with an AuthenticationException, which
        // Kestrel logs at debug level, instead of continuing without a
        // certificate and triggering an unhandled NotSupportedException error
        Console.WriteLine($"NO-CERT:    {context?.ClientHelloInfo.ServerName} ${context?.Connection?.RemoteEndPoint}");
        throw new AuthenticationException($"No certificate available for {sniHostname}");
      }

      Console.WriteLine($"ACCEPT:     {context?.ClientHelloInfo.ServerName} ${context?.Connection?.RemoteEndPoint}");

      // count the TLS connection on the website chosen by SNI; the closed token fires
      // whether the handshake completes or not, so the counter always comes back down
      var connectionCounters = _traffic.For(websiteContext.Website.Id);
      connectionCounters.ConnectionOpened();
      context.Connection.ConnectionClosed.Register(static state => ((TrafficCounters)state!).ConnectionClosed(), connectionCounters);

      // Custom implementation to support full cert chain (unedited by .net) ivm letsencrypt dual root certs for android
      // https://github.com/dotnet/aspnetcore/issues/21513#issuecomment-914370034
      var options = new SslServerAuthenticationOptions
      {
        // Don't go online to retrieve cert chain
        ServerCertificateContext = certificateContext,
      };

      if (ConfigureOptions != null)
        options = ConfigureOptions(options);

      return options;
    }






    public async Task<AcmeAccount> GetAccount(WebsiteWithCertificate context)
    {
      var account = default(AcmeAccount);
      if (!ShortGuid.IsEmpty(context.Website.AcmeAccount))
        account = await _services.AcmeAccount().GetById(context.Website.AcmeAccount);

      if (account == null)
      {
        var defaultAccount = await _services.AcmeAccount().FindDefault();
        if (defaultAccount == null)
          throw new Exception("Default certificate account not found");

        var website = await _services.Website().GetById(context.Website.Id);
        website.AcmeAccount = defaultAccount.Id;
        await _services.Website().Save(website, Context.Empty);

        account = defaultAccount;
      }

      return account;
    }

    public async Task SetAccount(AcmeAccount account, WebsiteWithCertificate website)
    {
      var acmeAccount = await _services.AcmeAccount().GetById(account.Id);
      acmeAccount.Key = account.Key;
      acmeAccount.AccountUrl = account.AccountUrl;
      await _services.AcmeAccount().Save(acmeAccount, Context.Empty);
    }


    public void Dispose()
    {
    }

  }



}
