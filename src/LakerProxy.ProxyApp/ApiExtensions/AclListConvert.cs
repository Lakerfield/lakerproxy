using System.Collections.Generic;
using System.Linq;
using Entity = LakerProxy.Models.AclList;
using WebEntity = LakerProxy.WebApi.Models.AclList;

namespace LakerProxy.ProxyApp.ApiExtensions
{
  public static class AclListConvert
  {
    public static WebEntity ToWeb(this Entity entity, IEnumerable<string> usedBy = null)
    {
      if (entity == null)
        return null;

      return new WebEntity()
      {
        Id = entity.Id,
        Name = entity.Name ?? "",
        Entries = entity.Entries.ToList(),
        Comments = entity.Comments ?? "",
        UsedBy = usedBy?.OrderBy(h => h, System.StringComparer.OrdinalIgnoreCase).ToList() ?? new List<string>(),
      };
    }
  }
}
