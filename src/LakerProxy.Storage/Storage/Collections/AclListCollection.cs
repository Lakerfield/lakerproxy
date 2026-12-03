using System;
using System.Linq;
using System.Threading.Tasks;
using Lakerfield;
using Lakerfield.Runtime;
using Lakerfield.Storage;
using LakerProxy.Service;
using MongoDB.Driver;
using Entity = LakerProxy.Models.AclList;

namespace LakerProxy.Storage.Collections
{
  using static Builders<Entity>;

  public class AclListCollection : ABaseObservableCollection<Entity>, IAclListCollection
  {
    protected override async Task Initialize(IMongoDatabase database, AppServices services)
    {
      await base.Initialize(database, services);

      await Collection.Indexes.CreateOneAsync(new CreateIndexModel<Entity>(
        IndexKeys
          .Ascending(e => e.Name),
            new CreateIndexOptions()
            {
              Unique = true,
            })).ConfigureAwait(false);
    }

    public Task<Entity?> Find(string name)
    {
      name = AclLabel.NormalizeName(name);
      return Collection.Find(Filter.Eq(e => e.Name, name)).FirstOrDefaultAsync();
    }

    public Task Save(Entity entity, Context context, IAppTransaction? transaction = default)
    {
      entity.Name = AclLabel.NormalizeName(entity.Name);
      if (!AclLabel.IsValidName(entity.Name))
        throw new ArgumentOutOfRangeException(nameof(entity), $"Invalid acl list name '{entity.Name}': use letters, digits, '-' and '_'");

      entity.Entries = entity.Entries
        .Select(e => (e ?? "").Trim())
        .Where(e => e.Length > 0)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

      return Collection.Save(entity, context, transaction);
    }

    public Task Delete(Entity entity, Context context, IAppTransaction? transaction = default)
    {
      return Collection.Delete(entity, context, transaction);
    }
  }
}
