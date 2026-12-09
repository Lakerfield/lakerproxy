using System;
using System.Collections.Generic;
using System.IO;

namespace LakerProxy.ProxyApp.Security;

/// <summary>
/// The content of one feed as handed to the loader: the lines of its last successful download
/// (none when it never succeeded) and how the last attempt went.
/// </summary>
public sealed class BlocklistFeedContent
{
  public string Url { get; }
  public IEnumerable<string> Lines { get; }
  public DateTime? LastSuccessUtc { get; }
  public string LastError { get; }

  public BlocklistFeedContent(string url, IEnumerable<string> lines, DateTime? lastSuccessUtc, string lastError)
  {
    Url = url;
    Lines = lines;
    LastSuccessUtc = lastSuccessUtc;
    LastError = lastError ?? "";
  }
}

public sealed class BlocklistFeedLoader
{
  private readonly MaliciousIpBlocklist _blocklist;

  public BlocklistFeedLoader(MaliciousIpBlocklist blocklist)
  {
    _blocklist = blocklist;
  }

  public void ReloadFromFile(string path)
  {
    ReloadFromFeeds(new[] { new BlocklistFeedContent(path, File.ReadLines(path), DateTime.UtcNow, "") });
  }

  public int ReloadFromLines(IEnumerable<string> lines)
  {
    return ReloadFromFeeds(new[] { new BlocklistFeedContent("", lines, DateTime.UtcNow, "") });
  }

  /// <summary>
  /// Parses plain "ip" / "ip/cidr" lines and the dshield block.txt format
  /// ("startip&lt;TAB&gt;endip&lt;TAB&gt;netmask&lt;TAB&gt;...") from one or more feeds
  /// and replaces the feed snapshot with the combined result. Unparsable lines
  /// are skipped. Returns the number of entries added. The catalog (which entry came from
  /// which feed, download status, counters) is replaced as well; the counters of feeds and
  /// entries that are still there carry on.
  /// </summary>
  public int ReloadFromFeeds(IEnumerable<BlocklistFeedContent> feeds)
  {
    var previousFeeds = new Dictionary<string, BlocklistFeed>(StringComparer.OrdinalIgnoreCase);
    foreach (var previous in _blocklist.FeedCatalog.Feeds)
      previousFeeds[previous.Url] = previous;

    var builder = new IpBlocklistBuilder();
    var catalogFeeds = new List<BlocklistFeed>();
    var count = 0;

    foreach (var feed in feeds)
    {
      previousFeeds.TryGetValue(feed.Url, out var previous);
      var previousEntries = new Dictionary<string, BlocklistFeedEntry>(StringComparer.Ordinal);
      if (previous != null)
      {
        foreach (var entry in previous.Entries)
          previousEntries[entry.Text] = entry;
      }

      var feedCounters = previous?.Counters ?? new BlockCounters();
      var entries = new List<BlocklistFeedEntry>();

      foreach (var text in ParseLines(feed.Lines))
      {
        if (!builder.TryAdd(text, out var ipv4, out var ipv6Prefix64))
          continue;

        var counters = previousEntries.TryGetValue(text, out var previousEntry) ? previousEntry.Counters : new BlockCounters();
        entries.Add(new BlocklistFeedEntry(text, ipv4, ipv6Prefix64, counters, feedCounters));
      }

      count += entries.Count;
      catalogFeeds.Add(new BlocklistFeed(feed.Url, feed.LastSuccessUtc, feed.LastError, feedCounters, entries));
    }

    // an empty result is most likely a broken download, keep the old snapshot. The catalog
    // is replaced either way: it also says that (and why) a feed could not be downloaded.
    if (count > 0)
      _blocklist.ReplaceFeedSnapshot(builder.Build());
    _blocklist.ReplaceFeedCatalog(new BlocklistFeedCatalog(catalogFeeds));

    return count;
  }

  private static IEnumerable<string> ParseLines(IEnumerable<string> lines)
  {
    foreach (var rawLine in lines)
    {
      var line = rawLine.Trim();

      if (line.Length == 0)
        continue;

      if (line.StartsWith('#'))
        continue;

      var fields = line.Split('\t', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
      if (fields.Length == 0)
        continue;

      // dshield block.txt: first field is the network start, third the netmask
      yield return fields.Length >= 3 && int.TryParse(fields[2], out var netmask)
        ? $"{fields[0]}/{netmask}"
        : fields[0];
    }
  }
}

/* Voorbeeld bestand:

# IPv4
185.220.100.0/22
45.155.204.17

# IPv6
2a0b:f4c0::/32
2001:db8::bad:cafe
*/
