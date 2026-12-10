using System.Collections.Generic;
using System.Linq;
using Entity = LakerProxy.Models.ScanRule;
using WebEntity = LakerProxy.WebApi.Models.ScanRule;

namespace LakerProxy.ProxyApp.ApiExtensions
{
  public static class ScanRuleConvert
  {
    public static WebEntity ToWeb(this Entity entity, IEnumerable<string> skippedBy = null)
    {
      if (entity == null)
        return null;

      return new WebEntity()
      {
        Id = entity.Id,
        Code = entity.Code ?? "",
        Name = entity.Name ?? "",
        Enabled = entity.Enabled,
        Patterns = entity.Patterns.ToList(),
        Regex = entity.Regex ?? "",
        Score = entity.Score,
        BlockPermanently = entity.BlockPermanently,
        Comments = entity.Comments ?? "",
        SkippedBy = skippedBy?.OrderBy(h => h, System.StringComparer.OrdinalIgnoreCase).ToList() ?? new List<string>(),
      };
    }
  }
}
