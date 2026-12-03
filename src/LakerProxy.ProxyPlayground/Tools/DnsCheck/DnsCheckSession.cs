using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using LakerProxy.WebApi;
using LakerProxy.WebApi.Models;

namespace LakerProxy.ProxyPlayground.Tools.DnsCheck
{
  /// <summary>
  /// One DNS check run: resolves the proxy server addresses once and checks websites
  /// against them. Shared by the websites grid (all rows) and the website editor (one website).
  /// No UI dependencies.
  /// </summary>
  public class DnsCheckSession
  {
    private readonly DnsChecker _checker = new DnsChecker();
    private readonly string _probeLabel = DnsChecker.NewProbeLabel();

    // addresses of every server hostname, keyed by server name (Website.Servers holds names)
    private readonly Dictionary<string, IReadOnlyList<IPAddress>> _serverAddresses = new Dictionary<string, IReadOnlyList<IPAddress>>(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _proxyServerNames = new List<string>();

    private DnsCheckSession()
    {
    }

    public static async Task<DnsCheckSession> CreateAsync(LakerProxyApiClient client, CancellationToken ct)
    {
      var session = new DnsCheckSession();
      var servers = await client.ServerGet();

      await Task.WhenAll(servers.Select(async server =>
      {
        var addresses = await session._checker.ResolveServerAsync(server.Hostname, ct);
        lock (session._serverAddresses)
          session._serverAddresses[server.Name] = addresses;
      }));

      session._proxyServerNames.AddRange(servers
        .Where(s => s.Services.HasFlag(ServerServices.Proxy))
        .Select(s => s.Name));

      return session;
    }

    /// <summary>
    /// Why a website is not checked, null when it can be checked
    /// </summary>
    public static string SkipReason(Website entity)
    {
      if (entity.Kind == WebsiteKind.Offline)
        return "website is offline";
      if (string.Equals(DnsChecker.Normalize(entity.Hostname), "localhost", StringComparison.OrdinalIgnoreCase))
        return "localhost";
      if (string.IsNullOrWhiteSpace(entity.Hostname))
        return "no hostname";
      return null;
    }

    /// <summary>
    /// A, AAAA and DNSSEC verdicts for one website; the expected addresses are those of the
    /// linked servers, or of every proxy server when the website has none.
    /// </summary>
    public async Task<(DnsCheckResult V4, DnsCheckResult V6, DnssecCheckResult Dnssec, AcmeCnameCheckResult Acme)> CheckAsync(Website entity, CancellationToken ct)
    {
      var acme = CheckAcmeCnameAsync(entity, ct);
      var names = DnsChecker.NamesToCheck(entity.Hostname, entity.Scope, _probeLabel);
      var serverNames = entity.Servers.Count > 0 ? entity.Servers : _proxyServerNames;
      var expected = serverNames
        .SelectMany(name => _serverAddresses.TryGetValue(name, out var addresses)
          ? addresses.Select(ip => (Server: name, Ip: ip))
          : Enumerable.Empty<(string Server, IPAddress Ip)>())
        .ToList();

      var v4 = _checker.CheckAsync(names, entity.Scope, AddressFamily.InterNetwork, expected, ct);
      var v6 = _checker.CheckAsync(names, entity.Scope, AddressFamily.InterNetworkV6, expected, ct);
      await Task.WhenAll(v4, v6);

      // dnssec verdict comes from the same answers (DO bit is set on every query)
      var dnssec = await _checker.EvaluateDnssecAsync(entity.Hostname, v4.Result.Lookups.Concat(v6.Result.Lookups).ToList(), ct);

      return (v4.Result, v6.Result, dnssec, await acme);
    }

    /// <summary>
    /// Name of the CNAME record that delegates dns-01 validation: _acme-challenge.{hostname}
    /// </summary>
    public static string AcmeCnameName(string hostname)
    {
      hostname = DnsChecker.Normalize(hostname);
      if (hostname.StartsWith("*."))
        hostname = hostname.Substring(2);
      return hostname.Length == 0 ? "" : $"_acme-challenge.{hostname}";
    }

    /// <summary>
    /// Wildcard certificates are validated with dns-01: the _acme-challenge CNAME must point to
    /// the challenge label the server computed on save.
    /// </summary>
    public async Task<AcmeCnameCheckResult> CheckAcmeCnameAsync(Website entity, CancellationToken ct)
    {
      if (entity.Scope is not (CertificateScope.Wildcard or CertificateScope.WildcardWithApex))
        return AcmeCnameCheckResult.Skipped("http-01, no CNAME needed");

      var expected = DnsChecker.Normalize(entity.AcmeChallengeLabel);
      if (expected.Length == 0)
        return AcmeCnameCheckResult.Skipped("challenge label available after first save");

      var name = AcmeCnameName(entity.Hostname);
      var lookup = await _checker.LookupCnameAsync(name, ct);
      var found = lookup.CnameChain.Select(DnsChecker.Normalize).ToArray();

      var status = lookup.Error != null ? AcmeCnameStatus.Error
        : lookup.NxDomain || found.Length == 0 ? AcmeCnameStatus.Missing
        : found.Contains(expected) ? AcmeCnameStatus.Ok
        : AcmeCnameStatus.Mismatch;

      return new AcmeCnameCheckResult
      {
        Status = status,
        Name = name,
        Expected = expected,
        Found = found,
        Lookup = lookup,
        Message = status == AcmeCnameStatus.Error ? lookup.Error : "",
      };
    }
  }
}
