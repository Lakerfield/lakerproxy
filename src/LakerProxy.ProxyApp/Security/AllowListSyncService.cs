using System;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lakerfield.Runtime;
using LakerProxy.ProxyApp.ApiExtensions;
using Microsoft.Extensions.Hosting;

namespace LakerProxy.ProxyApp.Security;

/// <summary>
/// Keeps the allow list of this server from the database in force: Server.AllowAcl of its own
/// document, with every "@name" replaced by the entries of that acl list. It is rebuilt
/// whenever a server or an acl list changes. The allow list of the configuration file is not
/// touched and always holds, also when the database cannot be read.
/// </summary>
internal sealed class AllowListSyncService : BackgroundService
{
  private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(500);

  private readonly MaliciousIpBlocklist _blocklist;
  private readonly AppServices _services;

  public AllowListSyncService(MaliciousIpBlocklist blocklist, AppServices services)
  {
    _blocklist = blocklist;
    _services = services;
  }

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    // every notification of either collection (the initial load included) asks for a rebuild;
    // a burst counts as one
    var changes = _services.Server().ObserveAll().Select(_ => Unit.Default)
      .Merge(_services.AclList().ObserveAll().Select(_ => Unit.Default))
      .Throttle(Settle);

    using var subscription = changes
      .Select(_ => Observable.FromAsync(Reload))
      .Concat()
      .Subscribe(
        _ => { },
        exception => Console.WriteLine($"ALLOW-LIST-SYNC: the change stream stopped, the allow list stays as it is: {exception.Message}"));

    try
    {
      await Task.Delay(Timeout.Infinite, stoppingToken);
    }
    catch (OperationCanceledException)
    {
    }
  }

  private async Task Reload()
  {
    try
    {
      var server = await _services.Server().Find(Environment.MachineName);
      var lists = (await _services.AclList().GetAll())
        .GroupBy(l => l.Name, StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

      var entries = AclListExpander.Expand(
        server?.AllowAcl,
        lists,
        name => Console.WriteLine($"ALLOW-LIST-SYNC: unknown acl list '{AclLabel.Format(name)}' in the allow list of this server"));

      var builder = new IpBlocklistBuilder();
      foreach (var entry in entries)
      {
        var text = AclEntry.StripComment(entry);
        // one bad line must not take the rest of the allow list down
        if (!builder.TryAdd(text, out var error))
          Console.WriteLine($"ALLOW-LIST-SYNC: skipped '{text}': {error}");
      }

      _blocklist.ReplaceStoredAllowSnapshot(builder.Build());
    }
    catch (Exception e)
    {
      Console.WriteLine($"ALLOW-LIST-SYNC: reading the allow list failed, the previous one stays in force: {e.Message}");
    }
  }
}
