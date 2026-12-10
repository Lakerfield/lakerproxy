using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lakerfield;
using Lakerfield.Acme;
using Lakerfield.Runtime;
using LakerProxy.Models;

namespace LakerProxy.ProxyApp.ApiExtensions
{
  /// <summary>
  /// Per-request cache of server names and acme account codes. The list endpoints
  /// convert many entities in one go; loading the (small) server and acme account
  /// collections once avoids a MongoDB round trip per entity, which adds up when
  /// MongoDB is not on the same machine.
  /// </summary>
  public sealed class ApiLookups
  {
    private readonly AppServices _services;
    private Dictionary<ShortGuid, Server>? _servers;
    private Dictionary<ShortGuid, string>? _acmeAccountCodes;
    private Dictionary<string, AclList>? _aclLists;
    private Dictionary<ShortGuid, string>? _scanRuleCodes;

    public ApiLookups(AppServices services)
    {
      _services = services;
    }

    public async ValueTask<Server?> Server(ShortGuid id)
    {
      if (ShortGuid.IsEmpty(id))
        return null;

      _servers ??= (await _services.Server().GetAll())
        .GroupBy(s => s.Id)
        .ToDictionary(g => g.Key, g => g.First());

      return _servers.GetValueOrDefault(id);
    }

    public async ValueTask<string> ServerName(ShortGuid id)
    {
      return (await Server(id))?.Name ?? "";
    }

    /// <summary>
    /// The dns-01 delegation target for a hostname on the given server, for example
    /// shop-example-com.acme.proxy1.example.com. Empty when the server is unknown or has no zone.
    /// </summary>
    public async ValueTask<string> AcmeChallengeLabel(ShortGuid serverId, string hostname)
    {
      var zone = (await Server(serverId))?.AcmeChallengeZone?.Trim('.');
      if (string.IsNullOrWhiteSpace(zone) || string.IsNullOrWhiteSpace(hostname))
        return "";

      return $"{AcmeDnsNameHelper.DomainToPrefix(hostname)}.{zone}";
    }

    public async ValueTask<string> AcmeAccountCode(ShortGuid id)
    {
      if (ShortGuid.IsEmpty(id))
        return "";

      _acmeAccountCodes ??= (await _services.AcmeAccount().GetAll())
        .GroupBy(a => a.Id)
        .ToDictionary(g => g.Key, g => g.First().Code ?? "");

      return _acmeAccountCodes.GetValueOrDefault(id, "");
    }

    /// <summary>
    /// Empty for a rule that no longer exists
    /// </summary>
    public async ValueTask<string> ScanRuleCode(ShortGuid id)
    {
      if (ShortGuid.IsEmpty(id))
        return "";

      _scanRuleCodes ??= (await _services.ScanRule().GetAll())
        .GroupBy(r => r.Id)
        .ToDictionary(g => g.Key, g => g.First().Code ?? "");

      return _scanRuleCodes.GetValueOrDefault(id, "");
    }

    /// <summary>
    /// FilterAcl with every "@name" replaced by the entries of that list; an unknown
    /// list contributes nothing, exactly like the proxy treats it at runtime
    /// </summary>
    public async ValueTask<List<string>> ResolveFilterAcl(IEnumerable<string> filterAcl)
    {
      _aclLists ??= (await _services.AclList().GetAll())
        .GroupBy(l => l.Name, StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

      return AclListExpander.Expand(filterAcl, _aclLists, null);
    }
  }
}
