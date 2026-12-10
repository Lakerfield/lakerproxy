using System;
using System.Linq;
using System.Threading.Tasks;
using Lakerfield;
using Lakerfield.Runtime;
using Lakerfield.Storage;
using LakerProxy.Models;
using LakerProxy.Service;
using MongoDB.Driver;
using Entity = LakerProxy.Models.ScanRule;

namespace LakerProxy.Storage.Collections
{
  using static Builders<Entity>;

  public class ScanRuleCollection : ABaseObservableCollection<Entity>, IScanRuleCollection
  {
    protected override async Task Initialize(IMongoDatabase database, AppServices services)
    {
      await base.Initialize(database, services);

      await Collection.Indexes.CreateOneAsync(new CreateIndexModel<Entity>(
        IndexKeys
          .Ascending(e => e.Code),
            new CreateIndexOptions()
            {
              Unique = true,
            })).ConfigureAwait(false);
    }

    public Task<Entity?> Find(string code)
    {
      code = AclLabel.NormalizeName(code);
      return Collection.Find(Filter.Eq(e => e.Code, code)).FirstOrDefaultAsync();
    }

    public Task Save(Entity entity, Context context, IAppTransaction? transaction = default)
    {
      entity.Code = AclLabel.NormalizeName(entity.Code);
      if (!AclLabel.IsValidName(entity.Code))
        throw new ArgumentOutOfRangeException(nameof(entity), $"Invalid scan rule code '{entity.Code}': use letters, digits, '-' and '_'");

      entity.Patterns = entity.Patterns
        .Select(p => (p ?? "").Trim())
        .Where(p => p.Length > 0)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();
      entity.Regex = (entity.Regex ?? "").Trim();

      return Collection.Save(entity, context, transaction);
    }

    public Task Delete(Entity entity, Context context, IAppTransaction? transaction = default)
    {
      return Collection.Delete(entity, context, transaction);
    }
  }

  public class ScanSettingsCollection : ABaseObservableCollection<ScanSettings>, IScanSettingsCollection
  {
    /// <summary>
    /// The one settings document; null when it was never saved
    /// </summary>
    public Task<ScanSettings?> Get()
    {
      return Collection.Find(Builders<ScanSettings>.Filter.Empty).FirstOrDefaultAsync();
    }

    public Task Save(ScanSettings entity, Context context, IAppTransaction? transaction = default)
    {
      return Collection.Save(entity, context, transaction);
    }
  }
}
