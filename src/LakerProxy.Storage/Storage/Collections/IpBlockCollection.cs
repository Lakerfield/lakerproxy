using System;
using System.Threading.Tasks;
using Lakerfield;
using Lakerfield.Runtime;
using Lakerfield.Storage;
using LakerProxy.Service;
using MongoDB.Driver;
using Entity = LakerProxy.Models.IpBlock;

namespace LakerProxy.Storage.Collections
{
  using static Builders<Entity>;

  public class IpBlockCollection : ABaseObservableCollection<Entity>, IIpBlockCollection
  {
    protected override async Task Initialize(IMongoDatabase database, AppServices services)
    {
      await base.Initialize(database, services);

      await Collection.Indexes.CreateOneAsync(new CreateIndexModel<Entity>(
        IndexKeys
          .Ascending(e => e.Address),
            new CreateIndexOptions()
            {
              Unique = true,
            })).ConfigureAwait(false);

      // the database removes a block itself once it has run out
      await Collection.Indexes.CreateOneAsync(new CreateIndexModel<Entity>(
        IndexKeys
          .Ascending(e => e.ExpiresAt),
            new CreateIndexOptions()
            {
              ExpireAfter = TimeSpan.Zero,
            })).ConfigureAwait(false);
    }

    public Task Block(string address, DateTime expiresAtUtc, string source, string reason, bool keepDescription, string server)
    {
      // one atomic upsert, so servers blocking the same address at the same moment end up
      // with one document: the end only ever moves later, the id is set once
      var update = Update
        .Max(e => e.ExpiresAt, expiresAtUtc)
        .SetOnInsert(e => e.Id, ShortGuid.NewGuid())
        .SetOnInsert(e => e.CreatedAt, DateTime.UtcNow)
        .SetOnInsert(e => e.Server, server ?? "");

      update = keepDescription
        ? update.SetOnInsert(e => e.Source, source ?? "").SetOnInsert(e => e.Reason, reason ?? "")
        : update.Set(e => e.Source, source ?? "").Set(e => e.Reason, reason ?? "");

      return Collection.UpdateOneAsync(
        Filter.Eq(e => e.Address, address),
        update,
        new UpdateOptions() { IsUpsert = true });
    }

    public Task Unblock(string address)
    {
      return Collection.DeleteOneAsync(Filter.Eq(e => e.Address, address));
    }
  }
}
