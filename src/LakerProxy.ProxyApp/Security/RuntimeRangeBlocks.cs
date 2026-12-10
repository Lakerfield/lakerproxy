using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace LakerProxy.ProxyApp.Security;

/// <summary>
/// A network of any size as a range of addresses, the way the feed snapshot keeps its entries:
/// ipv4 as the 32 bit address, ipv6 as the first 64 bits of the address.
/// </summary>
internal readonly struct RuntimeRange : IEquatable<RuntimeRange>
{
  public bool Ipv4 { get; }
  public ulong Start { get; }
  public ulong End { get; }

  /// <summary>"network/prefix", with the host bits of the network cleared.</summary>
  public string Text { get; }

  private RuntimeRange(bool ipv4, ulong start, ulong end, string text)
  {
    Ipv4 = ipv4;
    Start = start;
    End = end;
    Text = text;
  }

  /// <summary>
  /// False when the prefix length does not fit the address: 0..32 for ipv4, 0..64 for ipv6
  /// (ipv6 is judged on its first 64 bits, a longer prefix cannot be told apart).
  /// </summary>
  public static bool TryCreate(IPAddress network, int prefixLength, out RuntimeRange range)
  {
    range = default;
    network = IpAddressNumeric.Normalize(network);

    switch (network.AddressFamily)
    {
      case AddressFamily.InterNetwork:
        {
          if (prefixLength < 0 || prefixLength > 32)
            return false;
          var mask = prefixLength == 0 ? 0u : uint.MaxValue << (32 - prefixLength);
          var start = IpAddressNumeric.ToUInt32(network) & mask;
          var bytes = new byte[4];
          BinaryPrimitives.WriteUInt32BigEndian(bytes, start);
          range = new RuntimeRange(true, start, start | ~mask, $"{new IPAddress(bytes)}/{prefixLength}");
          return true;
        }

      case AddressFamily.InterNetworkV6:
        {
          if (prefixLength < 0 || prefixLength > 64)
            return false;
          var mask = prefixLength == 0 ? 0ul : ulong.MaxValue << (64 - prefixLength);
          var start = IpAddressNumeric.ToIpv6Prefix64(network) & mask;
          var bytes = new byte[16];
          BinaryPrimitives.WriteUInt64BigEndian(bytes, start);
          range = new RuntimeRange(false, start, start | ~mask, $"{new IPAddress(bytes)}/{prefixLength}");
          return true;
        }

      default:
        return false;
    }
  }

  public bool Equals(RuntimeRange other)
  {
    return Ipv4 == other.Ipv4 && Start == other.Start && End == other.End;
  }

  public override bool Equals(object? obj)
  {
    return obj is RuntimeRange other && Equals(other);
  }

  public override int GetHashCode()
  {
    return HashCode.Combine(Ipv4, Start, End);
  }
}

/// <summary>
/// The network blocks made at runtime (by hand): a short list of ranges of any size, next to
/// the index for single addresses. Like the feed snapshot the list is immutable and replaced
/// as a whole on every change, so a request reads it without a lock. There are only a few of
/// these, so a lookup simply walks the list; an empty list costs one read.
/// </summary>
internal sealed class RuntimeRangeBlocks
{
  private const long PermanentBlock = long.MaxValue;

  private sealed class Entry
  {
    public RuntimeRange Range { get; }
    public long ExpiresAtUtcTicks { get; }
    public RuntimeBlockInfo Info { get; }

    public Entry(RuntimeRange range, long expiresAtUtcTicks, RuntimeBlockInfo info)
    {
      Range = range;
      ExpiresAtUtcTicks = expiresAtUtcTicks;
      Info = info;
    }
  }

  private readonly object _writeLock = new();
  private Entry[] _entries = Array.Empty<Entry>();

  public bool IsEmpty => Volatile.Read(ref _entries).Length == 0;

  public bool TryFindIpv4(uint value, long nowUtcTicks, out RuntimeBlockInfo? info)
  {
    return TryFind(true, value, nowUtcTicks, out info);
  }

  public bool TryFindIpv6Prefix64(ulong value, long nowUtcTicks, out RuntimeBlockInfo? info)
  {
    return TryFind(false, value, nowUtcTicks, out info);
  }

  private bool TryFind(bool ipv4, ulong value, long nowUtcTicks, out RuntimeBlockInfo? info)
  {
    foreach (var entry in Volatile.Read(ref _entries))
    {
      if (entry.Range.Ipv4 != ipv4 || value < entry.Range.Start || value > entry.Range.End)
        continue;
      if (entry.ExpiresAtUtcTicks <= nowUtcTicks)
        continue;
      info = entry.Info;
      return true;
    }

    info = null;
    return false;
  }

  /// <summary>
  /// Adds the range, or moves the end of the block on exactly this range: never earlier.
  /// No expiry: until the process ends. A block that exists keeps its counters, and with
  /// keepDescription also its source and reason.
  /// </summary>
  public void AddOrExtend(RuntimeRange range, long? expiresAtUtcTicks, long nowUtcTicks, DateTime createdAtUtc, string source, string reason, bool keepDescription)
  {
    var requested = expiresAtUtcTicks ?? PermanentBlock;

    lock (_writeLock)
    {
      var entries = new List<Entry>(_entries);
      var index = entries.FindIndex(e => e.Range.Equals(range));

      // a block that ran out but was not cleaned up yet starts over
      if (index >= 0 && entries[index].ExpiresAtUtcTicks <= nowUtcTicks)
      {
        entries.RemoveAt(index);
        index = -1;
      }

      if (index < 0)
      {
        var info = new RuntimeBlockInfo(createdAtUtc);
        info.Describe(source, reason);
        entries.Add(new Entry(range, requested, info));
      }
      else
      {
        var existing = entries[index];
        if (!keepDescription)
          existing.Info.Describe(source, reason);
        entries[index] = new Entry(range, Math.Max(existing.ExpiresAtUtcTicks, requested), existing.Info);
      }

      Volatile.Write(ref _entries, entries.ToArray());
    }
  }

  public bool Remove(RuntimeRange range)
  {
    lock (_writeLock)
    {
      var entries = new List<Entry>(_entries);
      if (entries.RemoveAll(e => e.Range.Equals(range)) == 0)
        return false;
      Volatile.Write(ref _entries, entries.ToArray());
      return true;
    }
  }

  public void RemoveExpired(long nowUtcTicks)
  {
    if (IsEmpty)
      return;

    lock (_writeLock)
    {
      var entries = new List<Entry>(_entries);
      if (entries.RemoveAll(e => e.ExpiresAtUtcTicks <= nowUtcTicks) > 0)
        Volatile.Write(ref _entries, entries.ToArray());
    }
  }

  /// <summary>
  /// The blocks in force; no expiry means until the process ends.
  /// </summary>
  public List<(string Text, DateTime? ExpiresAtUtc, RuntimeBlockInfo Info)> GetActive(long nowUtcTicks)
  {
    var result = new List<(string, DateTime?, RuntimeBlockInfo)>();
    foreach (var entry in Volatile.Read(ref _entries))
    {
      if (entry.ExpiresAtUtcTicks == PermanentBlock)
        result.Add((entry.Range.Text, null, entry.Info));
      else if (entry.ExpiresAtUtcTicks > nowUtcTicks)
        result.Add((entry.Range.Text, new DateTime(entry.ExpiresAtUtcTicks, DateTimeKind.Utc), entry.Info));
    }
    return result;
  }
}
