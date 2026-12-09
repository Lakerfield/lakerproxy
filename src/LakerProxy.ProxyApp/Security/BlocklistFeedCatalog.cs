using System;
using System.Collections.Generic;
using System.Threading;

namespace LakerProxy.ProxyApp.Security;

/// <summary>
/// What is known about the blocklist feeds, next to the merged snapshot that does the actual
/// blocking: which feed an entry came from, when the feed was last downloaded and how much
/// each entry and each feed stopped. Immutable apart from the counters; a refresh builds a
/// new catalog and carries the counters of feeds and entries that are still there.
/// </summary>
public sealed class BlocklistFeedCatalog
{
  // how far a lookup walks back from the nearest start: entries of different feeds can overlap
  private const int MaxLookBack = 64;

  public static readonly BlocklistFeedCatalog Empty = new(Array.Empty<BlocklistFeed>());

  private readonly BlocklistFeedEntry[] _ipv4;
  private readonly BlocklistFeedEntry[] _ipv6Prefix64;

  public IReadOnlyList<BlocklistFeed> Feeds { get; }

  public BlocklistFeedCatalog(IReadOnlyList<BlocklistFeed> feeds)
  {
    Feeds = feeds;

    var ipv4 = new List<BlocklistFeedEntry>();
    var ipv6 = new List<BlocklistFeedEntry>();
    foreach (var feed in feeds)
    {
      foreach (var entry in feed.Entries)
        (entry.Ipv4 != null ? ipv4 : ipv6).Add(entry);
    }

    ipv4.Sort(static (left, right) => left.Ipv4!.Value.Start.CompareTo(right.Ipv4!.Value.Start));
    ipv6.Sort(static (left, right) => left.Ipv6Prefix64!.Value.Start.CompareTo(right.Ipv6Prefix64!.Value.Start));
    _ipv4 = ipv4.ToArray();
    _ipv6Prefix64 = ipv6.ToArray();
  }

  /// <summary>
  /// Books a refused request or connection on the feed entry that covers the address, and on
  /// its feed. Only called for an address the snapshot already refused.
  /// </summary>
  public void CountIpv4(uint value, BlockedHit hit)
  {
    var entries = _ipv4;
    var index = LastStartAtOrBefore(entries, value, static entry => entry.Ipv4!.Value.Start);
    for (var i = index; i >= 0 && i > index - MaxLookBack; i--)
    {
      if (entries[i].Ipv4!.Value.End < value)
        continue;
      entries[i].Count(hit);
      return;
    }
  }

  public void CountIpv6Prefix64(ulong value, BlockedHit hit)
  {
    var entries = _ipv6Prefix64;
    var index = LastStartAtOrBefore(entries, value, static entry => entry.Ipv6Prefix64!.Value.Start);
    for (var i = index; i >= 0 && i > index - MaxLookBack; i--)
    {
      if (entries[i].Ipv6Prefix64!.Value.End < value)
        continue;
      entries[i].Count(hit);
      return;
    }
  }

  private static int LastStartAtOrBefore<TKey>(BlocklistFeedEntry[] entries, TKey value, Func<BlocklistFeedEntry, TKey> start)
    where TKey : IComparable<TKey>
  {
    var low = 0;
    var high = entries.Length - 1;
    var found = -1;

    while (low <= high)
    {
      var mid = low + ((high - low) >> 1);
      if (start(entries[mid]).CompareTo(value) <= 0)
      {
        found = mid;
        low = mid + 1;
      }
      else
      {
        high = mid - 1;
      }
    }

    return found;
  }
}

/// <summary>
/// Refused requests and connections, counted lock free.
/// </summary>
public sealed class BlockCounters
{
  private long _requests;
  private long _connections;

  public long Requests => Volatile.Read(ref _requests);
  public long Connections => Volatile.Read(ref _connections);

  public void Count(BlockedHit hit)
  {
    if (hit == BlockedHit.Connection)
      Interlocked.Increment(ref _connections);
    else
      Interlocked.Increment(ref _requests);
  }
}

/// <summary>
/// One configured feed: its entries as last downloaded and how the last download went.
/// </summary>
public sealed class BlocklistFeed
{
  public string Url { get; }

  /// <summary>Utc, the last download that succeeded; not set: never since the server started.</summary>
  public DateTime? LastSuccessUtc { get; }

  /// <summary>Why the last download failed; empty when it succeeded. The entries of the last success stay in force.</summary>
  public string LastError { get; }

  public BlockCounters Counters { get; }
  public IReadOnlyList<BlocklistFeedEntry> Entries { get; }

  public BlocklistFeed(string url, DateTime? lastSuccessUtc, string lastError, BlockCounters counters, IReadOnlyList<BlocklistFeedEntry> entries)
  {
    Url = url;
    LastSuccessUtc = lastSuccessUtc;
    LastError = lastError ?? "";
    Counters = counters;
    Entries = entries;
  }
}

/// <summary>
/// One line of a feed: an address or a network.
/// </summary>
public sealed class BlocklistFeedEntry
{
  private readonly BlockCounters _feedCounters;

  /// <summary>As the feed gave it: "ip" or "ip/prefix".</summary>
  public string Text { get; }
  public Ipv4Range? Ipv4 { get; }
  public Ipv6Prefix64Range? Ipv6Prefix64 { get; }
  public BlockCounters Counters { get; }

  public BlocklistFeedEntry(string text, Ipv4Range? ipv4, Ipv6Prefix64Range? ipv6Prefix64, BlockCounters counters, BlockCounters feedCounters)
  {
    Text = text;
    Ipv4 = ipv4;
    Ipv6Prefix64 = ipv6Prefix64;
    Counters = counters;
    _feedCounters = feedCounters;
  }

  public void Count(BlockedHit hit)
  {
    Counters.Count(hit);
    _feedCounters.Count(hit);
  }
}
