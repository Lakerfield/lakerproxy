using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Lakerfield;
using Lakerfield.Reactive;
using Lakerfield.Runtime;
using LakerProxy.Models;
using Microsoft.Extensions.Hosting;

namespace LakerProxy.ProxyApp.Security;

/// <summary>
/// Keeps the runtime blocks of this server and the IpBlock collection in the database the
/// same, in both directions. A block made here is in force at once and is written to the
/// database behind the request; what the database holds or another server writes is applied
/// here through the change stream of the collection. The counters stay with each server.
/// </summary>
internal sealed class IpBlockSyncService : BackgroundService, IRuntimeBlockStore
{
  private const int WriteQueueSize = 10_000;

  private readonly MaliciousIpBlocklist _blocklist;
  private readonly AppServices _services;

  // one reader, so the writes reach the database in the order they were made here
  private readonly Channel<Func<Task>> _writes = Channel.CreateBounded<Func<Task>>(
    new BoundedChannelOptions(WriteQueueSize)
    {
      SingleReader = true,
      FullMode = BoundedChannelFullMode.DropWrite,
    });

  // the address of every stored block seen: a delete only tells the id
  private readonly Dictionary<ShortGuid, string> _addresses = new();

  public IpBlockSyncService(MaliciousIpBlocklist blocklist, AppServices services)
  {
    _blocklist = blocklist;
    _services = services;
    _blocklist.Store = this;
  }

  public void Save(string address, DateTime expiresAtUtc, string source, string reason, bool keepDescription)
  {
    var server = Environment.MachineName.ToLower();
    // a full queue drops the write: the block still holds on this server, in memory
    _writes.Writer.TryWrite(() => _services.IpBlock().Block(address, expiresAtUtc, source, reason, keepDescription, server));
  }

  public void Delete(string address)
  {
    _writes.Writer.TryWrite(() => _services.IpBlock().Unblock(address));
  }

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    using var subscription = _services.IpBlock().ObserveAll().Subscribe(
      Apply,
      exception => Console.WriteLine($"IP-BLOCK-SYNC: the change stream stopped, blocks made on other servers no longer arrive: {exception.Message}"));

    try
    {
      while (await _writes.Reader.WaitToReadAsync(stoppingToken))
      {
        while (_writes.Reader.TryRead(out var write))
        {
          try
          {
            await write();
          }
          catch (Exception e)
          {
            Console.WriteLine($"IP-BLOCK-SYNC: write to the database failed: {e.Message}");
          }
        }
      }
    }
    catch (OperationCanceledException)
    {
    }
  }

  // the notifications of one subscription come one after another
  private void Apply(DataNotification<IpBlock> notification)
  {
    try
    {
      switch (notification)
      {
        case DeleteData<IpBlock> delete:
          Remove(delete.Id);
          break;

        case DeleteDataById<IpBlock> delete:
          Remove(delete.Id);
          break;

        case DataChange<IpBlock> change:
          {
            var block = change.Entity;
            if (block == null)
              break;
            _addresses[change.Id] = block.Address;

            if (!BlockTarget.TryParse(block.Address, false, out var address, out var rangePrefix, out var error))
            {
              Console.WriteLine($"IP-BLOCK-SYNC: skipped '{block.Address}': {error}");
              break;
            }

            var permanent = IpBlock.IsPermanent(block.ExpiresAt);
            _blocklist.ApplyStored(
              address,
              rangePrefix,
              permanent ? null : DateTime.SpecifyKind(block.ExpiresAt, DateTimeKind.Utc),
              DateTime.SpecifyKind(block.CreatedAt, DateTimeKind.Utc),
              block.Source,
              block.Reason);
            break;
          }
      }
    }
    catch (Exception e)
    {
      Console.WriteLine($"IP-BLOCK-SYNC: applying a change failed: {e.Message}");
    }
  }

  private void Remove(ShortGuid id)
  {
    if (!_addresses.Remove(id, out var text))
      return;
    if (BlockTarget.TryParse(text, false, out var address, out var rangePrefix, out _))
      _blocklist.RemoveStored(address, rangePrefix);
  }
}
