using System;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lakerfield;
using Lakerfield.Runtime;
using LakerProxy.Models;
using Microsoft.Extensions.Hosting;

namespace LakerProxy.ProxyApp.Security;

/// <summary>
/// The scan rules and limits in force on this server; replaced as a whole by the
/// ScanRuleSyncService, read by every request.
/// </summary>
public sealed class ScanRuleState
{
  private ScanRuleSet _current = ScanRuleSet.Empty;

  public ScanRuleSet Current
  {
    get { return Volatile.Read(ref _current); }
    set { Volatile.Write(ref _current, value ?? ScanRuleSet.Empty); }
  }
}

/// <summary>
/// Keeps the scan rules of this server the same as the ScanRule and ScanSettings collections
/// in the database: rebuilt whenever a rule or the settings change. On a database without
/// scan settings the default rules are created first, once.
/// </summary>
internal sealed class ScanRuleSyncService : BackgroundService
{
  private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(500);

  private readonly ScanRuleState _state;
  private readonly AppServices _services;

  public ScanRuleSyncService(ScanRuleState state, AppServices services)
  {
    _state = state;
    _services = services;
  }

  protected override async Task ExecuteAsync(CancellationToken stoppingToken)
  {
    await CreateDefaults();

    // every notification of either collection (the initial load included) asks for a rebuild;
    // a burst counts as one
    var changes = _services.ScanRule().ObserveAll().Select(_ => Unit.Default)
      .Merge(_services.ScanSettings().ObserveAll().Select(_ => Unit.Default))
      .Throttle(Settle);

    using var subscription = changes
      .Select(_ => Observable.FromAsync(Reload))
      .Concat()
      .Subscribe(
        _ => { },
        exception => Console.WriteLine($"SCAN-RULES:  the change stream stopped, the rules stay as they are: {exception.Message}"));

    try
    {
      await Task.Delay(Timeout.Infinite, stoppingToken);
    }
    catch (OperationCanceledException)
    {
    }
  }

  private async Task CreateDefaults()
  {
    try
    {
      if (await _services.ScanSettings().Get() != null)
        return;

      // the settings go first: they mark that the defaults were made, also for another
      // server that starts at the same moment
      await _services.ScanSettings().Save(new ScanSettings(), Context.Empty);

      foreach (var rule in ScanRuleDefaults.Create())
      {
        if (await _services.ScanRule().Find(rule.Code) != null)
          continue;
        rule.CreatedAt = DateTime.Now;
        await _services.ScanRule().Save(rule, Context.Empty);
      }
      Console.WriteLine("SCAN-RULES:  created the default scan rules and settings");
    }
    catch (Exception e)
    {
      Console.WriteLine($"SCAN-RULES:  creating the default scan rules failed: {e.Message}");
    }
  }

  private async Task Reload()
  {
    try
    {
      var settings = await _services.ScanSettings().Get() ?? new ScanSettings();
      var limits = new ScanLimits(
        Math.Max(1, settings.Threshold),
        TimeSpan.FromSeconds(Math.Max(1, settings.WindowSeconds)),
        TimeSpan.FromMinutes(Math.Max(1, settings.BlockMinutes)));

      var definitions = (await _services.ScanRule().GetAll())
        .Where(r => r.Enabled)
        .Select(r => new ScanRuleDefinition(r.Id, r.Code, r.Patterns, r.Regex, r.Score, r.BlockPermanently))
        .ToList();

      var set = ScanRuleSet.Build(definitions, limits, skipped => Console.WriteLine($"SCAN-RULES:  skipped rule {skipped}"));
      _state.Current = set;
      Console.WriteLine($"SCAN-RULES:  {set.Count} rule(s) in force, block at score {limits.Threshold} within {limits.Window.TotalSeconds:0} s for {limits.BlockDuration.TotalMinutes:0} min");
    }
    catch (Exception e)
    {
      Console.WriteLine($"SCAN-RULES:  reading the scan rules failed, the previous ones stay in force: {e.Message}");
    }
  }
}
