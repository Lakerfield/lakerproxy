using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Lakerfield;

namespace LakerProxy.ProxyApp.Security;

/// <summary>
/// When a scanning address is blocked: the score it has to reach within the window, and for
/// how long it is blocked then.
/// </summary>
public sealed record ScanLimits(int Threshold, TimeSpan Window, TimeSpan BlockDuration)
{
  public static readonly ScanLimits Default = new(100, TimeSpan.FromMinutes(5), TimeSpan.FromDays(1));
}

/// <summary>
/// A scan rule as the database holds it, in the form the rule set is built from.
/// </summary>
public sealed record ScanRuleDefinition(ShortGuid Id, string Code, IReadOnlyList<string> Patterns, string Regex, int Score, bool BlockPermanently);

/// <summary>
/// A scan rule ready to test a url with.
/// </summary>
public sealed class CompiledScanRule
{
  public ShortGuid Id { get; }
  public string Code { get; }
  public int Score { get; }
  public bool BlockPermanently { get; }

  // null: no patterns, the regex alone decides (and runs on every request)
  internal SearchValues<string>? Patterns { get; }
  // null: the patterns alone decide
  internal Regex? Regex { get; }

  internal CompiledScanRule(ShortGuid id, string code, int score, bool blockPermanently, SearchValues<string>? patterns, Regex? regex)
  {
    Id = id;
    Code = code;
    Score = score;
    BlockPermanently = blockPermanently;
    Patterns = patterns;
    Regex = regex;
  }

  /// <summary>
  /// The patterns are a cheap first check (one of them occurs in the text, case does not
  /// matter); with a regex as well the regex then has to match too.
  /// </summary>
  internal bool Matches(ReadOnlySpan<char> text)
  {
    if (Patterns != null && !text.ContainsAny(Patterns))
      return false;
    if (Regex == null)
      return true;

    try
    {
      return Regex.IsMatch(text);
    }
    catch (RegexMatchTimeoutException)
    {
      return false;
    }
  }
}

/// <summary>
/// The scan rules in force, immutable: replaced as a whole when a rule changes, so a request
/// reads it without a lock. A url is tested as it came in and, when it holds a '%', once
/// more url decoded ("/%2eenv" is "/.env"). All patterns together are one search, so a url
/// that holds none of them costs a single pass.
/// </summary>
public sealed class ScanRuleSet
{
  /// <summary>A longer url is tested on its first part only</summary>
  public const int MaxInspectedLength = 4096;

  private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(20);

  public static readonly ScanRuleSet Empty = new(Array.Empty<CompiledScanRule>(), null, false, ScanLimits.Default);

  private readonly CompiledScanRule[] _rules;
  // one of the patterns of any rule; null when no rule has patterns
  private readonly SearchValues<string>? _anyPattern;
  // a rule without patterns: every url has to go past the rules
  private readonly bool _alwaysCheck;

  public ScanLimits Limits { get; }
  public bool IsEmpty => _rules.Length == 0;
  public int Count => _rules.Length;

  private ScanRuleSet(CompiledScanRule[] rules, SearchValues<string>? anyPattern, bool alwaysCheck, ScanLimits limits)
  {
    _rules = rules;
    _anyPattern = anyPattern;
    _alwaysCheck = alwaysCheck;
    Limits = limits;
  }

  /// <summary>
  /// Why a rule cannot be used, or null: it needs a pattern or a regex, and the regex has to
  /// be one .NET can run without backtracking (so a hostile url cannot make it slow).
  /// </summary>
  public static string? Validate(IEnumerable<string>? patterns, string? regex)
  {
    var cleaned = CleanPatterns(patterns);
    if (cleaned.Count == 0 && string.IsNullOrWhiteSpace(regex))
      return "A rule needs at least one pattern or a regex";

    if (!string.IsNullOrWhiteSpace(regex))
    {
      try
      {
        CreateRegex(regex);
      }
      catch (Exception e)
      {
        return $"The regex cannot be used: {e.Message}";
      }
    }

    return null;
  }

  public static List<string> CleanPatterns(IEnumerable<string>? patterns)
  {
    return (patterns ?? Enumerable.Empty<string>())
      .Select(p => (p ?? "").Trim())
      .Where(p => p.Length > 0)
      .Distinct(StringComparer.OrdinalIgnoreCase)
      .ToList();
  }

  private static Regex CreateRegex(string regex)
  {
    return new Regex(
      regex.Trim(),
      RegexOptions.NonBacktracking | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
      RegexTimeout);
  }

  /// <summary>
  /// A rule that cannot be used is left out and reported, the others still count.
  /// </summary>
  public static ScanRuleSet Build(IEnumerable<ScanRuleDefinition> definitions, ScanLimits limits, Action<string>? skipped = null)
  {
    var rules = new List<CompiledScanRule>();
    var allPatterns = new List<string>();
    var alwaysCheck = false;

    foreach (var definition in definitions)
    {
      var error = Validate(definition.Patterns, definition.Regex);
      if (error != null)
      {
        skipped?.Invoke($"{definition.Code}: {error}");
        continue;
      }

      var patterns = CleanPatterns(definition.Patterns);
      var regex = string.IsNullOrWhiteSpace(definition.Regex) ? null : CreateRegex(definition.Regex);

      if (patterns.Count > 0)
        allPatterns.AddRange(patterns);
      else
        alwaysCheck = true;

      rules.Add(new CompiledScanRule(
        definition.Id,
        definition.Code,
        Math.Max(0, definition.Score),
        definition.BlockPermanently,
        patterns.Count > 0 ? SearchValues.Create(patterns.ToArray(), StringComparison.OrdinalIgnoreCase) : null,
        regex));
    }

    var anyPattern = allPatterns.Count > 0
      ? SearchValues.Create(allPatterns.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), StringComparison.OrdinalIgnoreCase)
      : null;

    return new ScanRuleSet(rules.ToArray(), anyPattern, alwaysCheck, limits);
  }

  /// <summary>
  /// The rules the url hits, each once; null when it hits none (the usual case, without an
  /// allocation). Rules in skip are not tested: the website opted out of them.
  /// </summary>
  public List<CompiledScanRule>? Match(string? url, IReadOnlySet<ShortGuid>? skip)
  {
    if (_rules.Length == 0 || string.IsNullOrEmpty(url))
      return null;

    var raw = url.Length > MaxInspectedLength ? url.AsSpan(0, MaxInspectedLength) : url.AsSpan();

    List<CompiledScanRule>? matches = null;
    Test(raw, skip, ref matches);

    if (raw.Contains('%'))
    {
      string decoded;
      try
      {
        decoded = Uri.UnescapeDataString(raw.ToString());
      }
      catch (Exception)
      {
        decoded = "";
      }

      if (decoded.Length > 0 && !raw.SequenceEqual(decoded))
        Test(decoded, skip, ref matches);
    }

    return matches;
  }

  private void Test(ReadOnlySpan<char> text, IReadOnlySet<ShortGuid>? skip, ref List<CompiledScanRule>? matches)
  {
    if (!_alwaysCheck && (_anyPattern == null || !text.ContainsAny(_anyPattern)))
      return;

    foreach (var rule in _rules)
    {
      if (skip != null && skip.Contains(rule.Id))
        continue;
      if (matches != null && matches.Contains(rule))
        continue;
      if (!rule.Matches(text))
        continue;

      (matches ??= new List<CompiledScanRule>()).Add(rule);
    }
  }
}

/// <summary>
/// What a scan hit leads to.
/// </summary>
public readonly record struct ScanVerdict(bool Block, bool Permanent, int Score, string Codes);

/// <summary>
/// The scan score of each address, in memory of this server: the scores of the rules it hit
/// within the window. An address that reaches the threshold is to be blocked and starts over.
/// </summary>
public sealed class ScanScoreTracker
{
  private const int PruneAbove = 10_000;

  private sealed class Entry
  {
    public long WindowEndUtcTicks;
    public int Score;
    public bool Permanent;
    public readonly SortedSet<string> Codes = new(StringComparer.Ordinal);
  }

  private readonly object _lock = new();
  private readonly Dictionary<IPAddress, Entry> _entries = new();
  private readonly TimeProvider _timeProvider;

  public ScanScoreTracker(TimeProvider? timeProvider = null)
  {
    _timeProvider = timeProvider ?? TimeProvider.System;
  }

  /// <summary>
  /// Adds the rules an address hit with one request. The window starts at the first hit; a
  /// rule that blocks permanently makes the block permanent once the threshold is reached.
  /// </summary>
  public ScanVerdict Add(IPAddress address, IReadOnlyList<CompiledScanRule> matches, ScanLimits limits)
  {
    ArgumentNullException.ThrowIfNull(address);

    if (address.IsIPv4MappedToIPv6)
      address = address.MapToIPv4();
    // an ipv6 block covers the whole /64, so the score is kept for the /64 as well
    if (address.AddressFamily == AddressFamily.InterNetworkV6)
    {
      var bytes = address.GetAddressBytes();
      Array.Clear(bytes, 8, 8);
      address = new IPAddress(bytes);
    }

    var nowUtcTicks = _timeProvider.GetUtcNow().UtcTicks;

    lock (_lock)
    {
      if (_entries.Count > PruneAbove)
        Prune(nowUtcTicks);

      if (!_entries.TryGetValue(address, out var entry) || nowUtcTicks > entry.WindowEndUtcTicks)
      {
        entry = new Entry { WindowEndUtcTicks = nowUtcTicks + limits.Window.Ticks };
        _entries[address] = entry;
      }

      foreach (var rule in matches)
      {
        entry.Score += rule.Score;
        entry.Permanent |= rule.BlockPermanently;
        entry.Codes.Add(rule.Code);
      }

      var block = entry.Score >= limits.Threshold;
      if (block)
        _entries.Remove(address);

      return new ScanVerdict(block, block && entry.Permanent, entry.Score, string.Join(", ", entry.Codes));
    }
  }

  private void Prune(long nowUtcTicks)
  {
    var expired = new List<IPAddress>();
    foreach (var pair in _entries)
      if (nowUtcTicks > pair.Value.WindowEndUtcTicks)
        expired.Add(pair.Key);

    foreach (var address in expired)
      _entries.Remove(address);
  }
}
