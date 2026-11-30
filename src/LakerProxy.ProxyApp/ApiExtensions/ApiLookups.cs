using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lakerfield;
using Lakerfield.Runtime;
using LakerProxy.Service;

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
    private Dictionary<ShortGuid, string>? _serverNames;
    private Dictionary<ShortGuid, string>? _acmeAccountCodes;

    public ApiLookups(AppServices services)
    {
      _services = services;
    }

    public async ValueTask<string> ServerName(ShortGuid id)
    {
      if (ShortGuid.IsEmpty(id))
        return "";

      _serverNames ??= (await _services.Server().GetAll())
        .GroupBy(s => s.Id)
        .ToDictionary(g => g.Key, g => g.First().Name ?? "");

      return _serverNames.GetValueOrDefault(id, "");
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
  }
}
