using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace LakerProxy.ProxyApp.Security;

public sealed class MaliciousIpBlocklist
{
  private readonly TimeProvider _timeProvider;

  private IpBlocklistSnapshot _feedSnapshot = IpBlocklistSnapshot.Empty;
  private IpBlocklistSnapshot _allowSnapshot = IpBlocklistSnapshot.Empty;

  private readonly RuntimeBlockIndex<uint> _runtimeIpv4 = new();
  private readonly RuntimeBlockIndex<ulong> _runtimeIpv6Prefix64 = new();

  private readonly RuntimeRangeBlocks _runtimeRanges = new();

  public const int MinIpv4RangePrefix = 8;
  public const int MinIpv6RangePrefix = 16;

  // bron, reden en tellers per runtime blokkade, naast de index die alleen de vervaltijd kent
  private readonly ConcurrentDictionary<uint, RuntimeBlockInfo> _infoIpv4 = new();
  private readonly ConcurrentDictionary<ulong, RuntimeBlockInfo> _infoIpv6Prefix64 = new();
  private readonly RuntimeBlockInfo _feedCounters = new(DateTime.UtcNow);
  private BlocklistFeedCatalog _feedCatalog = BlocklistFeedCatalog.Empty;

  public MaliciousIpBlocklist(TimeProvider? timeProvider = null)
  {
    _timeProvider = timeProvider ?? TimeProvider.System;
  }

  /// <summary>
  /// Atomisch vervangen van de externe/feed denylist.
  /// De bestaande snapshot blijft geldig voor requests die er al mee bezig zijn.
  /// </summary>
  public void ReplaceFeedSnapshot(IpBlocklistSnapshot snapshot)
  {
    ArgumentNullException.ThrowIfNull(snapshot);
    Volatile.Write(ref _feedSnapshot, snapshot);
  }

  /// <summary>
  /// Atomisch vervangen van de allow list. Adressen in de allow list worden
  /// nooit als geblokkeerd gerapporteerd en runtime blocks erop zijn een no-op,
  /// ongeacht feed of runtime blokkades.
  /// </summary>
  public void ReplaceAllowSnapshot(IpBlocklistSnapshot snapshot)
  {
    ArgumentNullException.ThrowIfNull(snapshot);
    Volatile.Write(ref _allowSnapshot, snapshot);
  }

  /// <summary>
  /// Controleert of een IP in de allow list staat.
  /// IPv6 wordt uitsluitend op de eerste 64 bits beoordeeld.
  /// </summary>
  public bool IsAllowed(IPAddress? address)
  {
    if (address is null)
      return false;

    address = IpAddressNumeric.Normalize(address);

    var snapshot = Volatile.Read(ref _allowSnapshot);

    return address.AddressFamily switch
    {
      AddressFamily.InterNetwork =>
          snapshot.ContainsIpv4(IpAddressNumeric.ToUInt32(address)),

      AddressFamily.InterNetworkV6 =>
          snapshot.ContainsIpv6Prefix64(IpAddressNumeric.ToIpv6Prefix64(address)),

      _ => false
    };
  }

  /// <summary>
  /// Controleert of een IP geblokkeerd is, zonder te tellen.
  /// IPv6 wordt uitsluitend op de eerste 64 bits beoordeeld.
  /// </summary>
  public bool IsBlocked(IPAddress? address)
  {
    return Find(address, out _) != BlockOrigin.None;
  }

  /// <summary>
  /// Controleert of een IP geblokkeerd is en telt de geweigerde request of verbinding bij
  /// de blokkade die hem tegenhield (runtime blokkade, of de feedregel met zijn feed).
  /// </summary>
  public bool IsBlocked(IPAddress? address, BlockedHit hit)
  {
    var origin = Find(address, out var info);
    if (origin == BlockOrigin.None)
      return false;

    if (origin == BlockOrigin.Runtime)
    {
      info?.Count(hit);
      return true;
    }

    // de feeds als geheel, en de feedregel (met zijn feed) die het adres dekt
    _feedCounters.Count(hit);
    var normalized = IpAddressNumeric.Normalize(address!);
    var catalog = Volatile.Read(ref _feedCatalog);
    if (normalized.AddressFamily == AddressFamily.InterNetwork)
      catalog.CountIpv4(IpAddressNumeric.ToUInt32(normalized), hit);
    else
      catalog.CountIpv6Prefix64(IpAddressNumeric.ToIpv6Prefix64(normalized), hit);
    return true;
  }

  /// <summary>
  /// Welke feeds er zijn, met hun regels, downloadstatus en tellers. Hoort bij de feed
  /// snapshot maar wordt los vervangen: de snapshot blokkeert, de catalogus beschrijft.
  /// </summary>
  public BlocklistFeedCatalog FeedCatalog => Volatile.Read(ref _feedCatalog);

  public void ReplaceFeedCatalog(BlocklistFeedCatalog catalog)
  {
    ArgumentNullException.ThrowIfNull(catalog);
    Volatile.Write(ref _feedCatalog, catalog);
  }

  private BlockOrigin Find(IPAddress? address, out RuntimeBlockInfo? info)
  {
    info = null;

    if (address is null)
      return BlockOrigin.None;

    address = IpAddressNumeric.Normalize(address);

    if (IsAllowed(address))
      return BlockOrigin.None;

    var nowUtcTicks = _timeProvider.GetUtcNow().UtcTicks;
    var snapshot = Volatile.Read(ref _feedSnapshot);

    switch (address.AddressFamily)
    {
      case AddressFamily.InterNetwork:
        {
          var key = IpAddressNumeric.ToUInt32(address);
          if (!_runtimeIpv4.IsEmpty && _runtimeIpv4.Contains(key, nowUtcTicks))
          {
            _infoIpv4.TryGetValue(key, out info);
            return BlockOrigin.Runtime;
          }
          if (!_runtimeRanges.IsEmpty && _runtimeRanges.TryFindIpv4(key, nowUtcTicks, out info))
            return BlockOrigin.Runtime;
          return snapshot.ContainsIpv4(key) ? BlockOrigin.Feed : BlockOrigin.None;
        }

      case AddressFamily.InterNetworkV6:
        {
          var key = IpAddressNumeric.ToIpv6Prefix64(address);
          if (!_runtimeIpv6Prefix64.IsEmpty && _runtimeIpv6Prefix64.Contains(key, nowUtcTicks))
          {
            _infoIpv6Prefix64.TryGetValue(key, out info);
            return BlockOrigin.Runtime;
          }
          if (!_runtimeRanges.IsEmpty && _runtimeRanges.TryFindIpv6Prefix64(key, nowUtcTicks, out info))
            return BlockOrigin.Runtime;
          return snapshot.ContainsIpv6Prefix64(key) ? BlockOrigin.Feed : BlockOrigin.None;
        }

      default:
        return BlockOrigin.None;
    }
  }

  private enum BlockOrigin
  {
    None,
    Runtime,
    Feed,
  }

  /// <summary>
  /// Voeg een tijdelijk runtime block toe voor een los adres.
  /// IPv6 blokkeert het gehele /64-prefix. Een heel netwerk gaat via BlockRange.
  /// Een bestaande blokkade wordt alleen verlengd, nooit verkort.
  /// Source (zie BlockSource) en reason zeggen wie of wat blokkeerde en waarom; bij een
  /// bestaande blokkade vervangen ze de vorige, de tellers lopen door. Met keepDescription
  /// houdt een bestaande blokkade zijn bron en reden (verlengen).
  /// </summary>
  public void Block(IPAddress address, TimeSpan duration, string source, string reason, bool keepDescription = false)
  {
    ArgumentNullException.ThrowIfNull(address);

    if (duration <= TimeSpan.Zero)
      throw new ArgumentOutOfRangeException(
          nameof(duration),
          "Block duration must be greater than zero.");

    address = IpAddressNumeric.Normalize(address);

    if (IsAllowed(address))
      return;

    var nowUtcTicks = _timeProvider.GetUtcNow().UtcTicks;
    var expiresAtUtcTicks = checked(nowUtcTicks + duration.Ticks);

    switch (address.AddressFamily)
    {
      case AddressFamily.InterNetwork:
        {
          var key = IpAddressNumeric.ToUInt32(address);
          _runtimeIpv4.AddOrExtend(key, expiresAtUtcTicks);
          Describe(_infoIpv4, key, source, reason, keepDescription);
          break;
        }

      case AddressFamily.InterNetworkV6:
        {
          var key = IpAddressNumeric.ToIpv6Prefix64(address);
          _runtimeIpv6Prefix64.AddOrExtend(key, expiresAtUtcTicks);
          Describe(_infoIpv6Prefix64, key, source, reason, keepDescription);
          break;
        }

      default:
        throw new NotSupportedException($"Unsupported address family: {address.AddressFamily}");
    }
  }

  /// <summary>
  /// Voeg een permanente runtime blokkade toe voor een los adres.
  /// IPv6 blokkeert het gehele /64-prefix.
  /// </summary>
  public void BlockPermanently(IPAddress address, string source, string reason, bool keepDescription = false)
  {
    ArgumentNullException.ThrowIfNull(address);

    address = IpAddressNumeric.Normalize(address);

    if (IsAllowed(address))
      return;

    switch (address.AddressFamily)
    {
      case AddressFamily.InterNetwork:
        {
          var key = IpAddressNumeric.ToUInt32(address);
          _runtimeIpv4.AddOrExtendPermanently(key);
          Describe(_infoIpv4, key, source, reason, keepDescription);
          break;
        }

      case AddressFamily.InterNetworkV6:
        {
          var key = IpAddressNumeric.ToIpv6Prefix64(address);
          _runtimeIpv6Prefix64.AddOrExtendPermanently(key);
          Describe(_infoIpv6Prefix64, key, source, reason, keepDescription);
          break;
        }

      default:
        throw new NotSupportedException($"Unsupported address family: {address.AddressFamily}");
    }
  }

  /// <summary>
  /// Blokkeert een heel netwerk: IPv4 van /8 tot /32, IPv6 van /16 tot /64. Geen duration
  /// betekent tot het proces stopt. Een bestaande blokkade op precies dit netwerk wordt alleen
  /// verlengd, nooit verkort. Adressen in de allow list blijven toegelaten. Geeft het netwerk
  /// terug zoals GetRuntimeBlocks het schrijft ("netwerk/prefix").
  /// </summary>
  public string BlockRange(IPAddress network, int prefixLength, TimeSpan? duration, string source, string reason, bool keepDescription = false)
  {
    ArgumentNullException.ThrowIfNull(network);

    if (duration != null && duration <= TimeSpan.Zero)
      throw new ArgumentOutOfRangeException(
          nameof(duration),
          "Block duration must be greater than zero.");

    var range = CreateRange(network, prefixLength);
    var now = _timeProvider.GetUtcNow();
    var expiresAtUtcTicks = duration == null ? (long?)null : checked(now.UtcTicks + duration.Value.Ticks);

    _runtimeRanges.AddOrExtend(range, expiresAtUtcTicks, now.UtcTicks, now.UtcDateTime, source, reason, keepDescription);
    return range.Text;
  }

  /// <summary>
  /// Verwijdert de runtime blokkade op precies dit netwerk. Blokkades op losse adressen
  /// erbinnen en feedregels blijven staan.
  /// </summary>
  public bool RemoveRuntimeRange(IPAddress network, int prefixLength)
  {
    ArgumentNullException.ThrowIfNull(network);
    return _runtimeRanges.Remove(CreateRange(network, prefixLength));
  }

  private static RuntimeRange CreateRange(IPAddress network, int prefixLength)
  {
    var minimum = IpAddressNumeric.Normalize(network).AddressFamily == AddressFamily.InterNetwork
      ? MinIpv4RangePrefix
      : MinIpv6RangePrefix;

    if (prefixLength < minimum || !RuntimeRange.TryCreate(network, prefixLength, out var range))
      throw new ArgumentOutOfRangeException(nameof(prefixLength), $"Prefix length {prefixLength} is not allowed for {network}.");

    return range;
  }

  // de blokkade zelf staat al in de index voordat de beschrijving erbij komt: een opruimronde
  // die er tussendoor loopt ziet dus een geldige blokkade en laat de beschrijving staan
  private void Describe<TKey>(ConcurrentDictionary<TKey, RuntimeBlockInfo> infos, TKey key, string source, string reason, bool keepDescription)
      where TKey : notnull
  {
    var created = false;
    var info = infos.GetOrAdd(key, _ =>
    {
      created = true;
      return new RuntimeBlockInfo(_timeProvider.GetUtcNow().UtcDateTime);
    });
    if (created || !keepDescription)
      info.Describe(source, reason);
  }

  /// <summary>
  /// Verwijdert uitsluitend een runtime blokkade op een los adres.
  /// Een block uit de feed snapshot blijft uiteraard actief, net als een blokkade op een
  /// netwerk waar het adres in valt (zie RemoveRuntimeRange).
  /// </summary>
  public bool RemoveRuntimeBlock(IPAddress address)
  {
    ArgumentNullException.ThrowIfNull(address);

    address = IpAddressNumeric.Normalize(address);

    switch (address.AddressFamily)
    {
      case AddressFamily.InterNetwork:
        {
          var key = IpAddressNumeric.ToUInt32(address);
          _infoIpv4.TryRemove(key, out _);
          return _runtimeIpv4.Remove(key);
        }

      case AddressFamily.InterNetworkV6:
        {
          var key = IpAddressNumeric.ToIpv6Prefix64(address);
          _infoIpv6Prefix64.TryRemove(key, out _);
          return _runtimeIpv6Prefix64.Remove(key);
        }

      default:
        return false;
    }
  }

  /// <summary>
  /// De runtime blokkades die nu gelden (handmatig en automatisch, niet de feed), als adres
  /// of netwerk. Een los IPv6 adres is het /64-prefix, geschreven als "prefix::/64"; een
  /// netwerk staat er als "netwerk/prefix" (RemoveRuntimeRange).
  /// Geen vervaltijd betekent: tot het proces stopt.
  /// </summary>
  public List<RuntimeBlock> GetRuntimeBlocks()
  {
    var nowUtcTicks = _timeProvider.GetUtcNow().UtcTicks;
    var result = new List<RuntimeBlock>();

    foreach (var (key, expiresAtUtc) in _runtimeIpv4.GetActive(nowUtcTicks))
    {
      var bytes = new byte[4];
      BinaryPrimitives.WriteUInt32BigEndian(bytes, key);
      _infoIpv4.TryGetValue(key, out var info);
      result.Add(new RuntimeBlock(new IPAddress(bytes).ToString(), expiresAtUtc, info));
    }

    foreach (var (key, expiresAtUtc) in _runtimeIpv6Prefix64.GetActive(nowUtcTicks))
    {
      var bytes = new byte[16];
      BinaryPrimitives.WriteUInt64BigEndian(bytes, key);
      _infoIpv6Prefix64.TryGetValue(key, out var info);
      result.Add(new RuntimeBlock($"{new IPAddress(bytes)}/64", expiresAtUtc, info));
    }

    foreach (var (text, expiresAtUtc, info) in _runtimeRanges.GetActive(nowUtcTicks))
      result.Add(new RuntimeBlock(text, expiresAtUtc, info));

    return result;
  }

  /// <summary>
  /// Wat de feeds samen hebben tegengehouden sinds de start van het proces. De tellers per
  /// feed en per feedregel staan in de FeedCatalog.
  /// </summary>
  public long FeedBlockedRequests => _feedCounters.Requests;
  public long FeedBlockedConnections => _feedCounters.Connections;

  /// <summary>
  /// Verwijdert verlopen tijdelijke runtime blokkades.
  /// Bedoeld om periodiek via BackgroundService aan te roepen.
  /// </summary>
  public void RemoveExpiredRuntimeBlocks()
  {
    var nowUtcTicks = _timeProvider.GetUtcNow().UtcTicks;

    _runtimeIpv4.RemoveExpired(nowUtcTicks);
    _runtimeIpv6Prefix64.RemoveExpired(nowUtcTicks);
    _runtimeRanges.RemoveExpired(nowUtcTicks);

    foreach (var entry in _infoIpv4)
    {
      if (!_runtimeIpv4.Contains(entry.Key, nowUtcTicks))
        _infoIpv4.TryRemove(entry.Key, out _);
    }

    foreach (var entry in _infoIpv6Prefix64)
    {
      if (!_runtimeIpv6Prefix64.Contains(entry.Key, nowUtcTicks))
        _infoIpv6Prefix64.TryRemove(entry.Key, out _);
    }
  }
}

/// <summary>
/// Wat er geweigerd werd: een request, of een verbinding nog voor de tls handshake.
/// </summary>
public enum BlockedHit
{
  Request,
  Connection,
}

/// <summary>
/// Wie of wat een runtime blokkade zette.
/// </summary>
public static class BlockSource
{
  /// <summary>Met de hand, vanuit de manager.</summary>
  public const string Manual = "manual";
  /// <summary>Herhaald mislukte logins op de management api.</summary>
  public const string AuthFailure = "auth-failure";
  /// <summary>Een request die het suspicious request filter herkende.</summary>
  public const string SuspiciousRequest = "suspicious-request";
  /// <summary>Geen runtime blokkade: een regel van een blocklist feed.</summary>
  public const string Feed = "feed";
}

/// <summary>
/// Bron, reden en tellers van een runtime blokkade.
/// </summary>
public sealed class RuntimeBlockInfo
{
  private Tuple<string, string> _description = Tuple.Create("", "");
  private long _requests;
  private long _connections;

  public DateTime CreatedAtUtc { get; }
  public string Source => Volatile.Read(ref _description).Item1;
  public string Reason => Volatile.Read(ref _description).Item2;
  public long Requests => Volatile.Read(ref _requests);
  public long Connections => Volatile.Read(ref _connections);

  public RuntimeBlockInfo(DateTime createdAtUtc)
  {
    CreatedAtUtc = createdAtUtc;
  }

  public void Describe(string source, string reason)
  {
    Volatile.Write(ref _description, Tuple.Create(source ?? "", reason ?? ""));
  }

  public void Count(BlockedHit hit)
  {
    if (hit == BlockedHit.Connection)
      Interlocked.Increment(ref _connections);
    else
      Interlocked.Increment(ref _requests);
  }
}

/// <summary>
/// Een geldende runtime blokkade zoals GetRuntimeBlocks hem teruggeeft.
/// </summary>
public sealed class RuntimeBlock
{
  public string Address { get; }
  public DateTime? ExpiresAtUtc { get; }
  public DateTime? CreatedAtUtc { get; }
  public string Source { get; }
  public string Reason { get; }
  public long BlockedRequests { get; }
  public long BlockedConnections { get; }

  public RuntimeBlock(string address, DateTime? expiresAtUtc, RuntimeBlockInfo? info)
  {
    Address = address;
    ExpiresAtUtc = expiresAtUtc;
    CreatedAtUtc = info?.CreatedAtUtc;
    Source = info?.Source ?? "";
    Reason = info?.Reason ?? "";
    BlockedRequests = info?.Requests ?? 0;
    BlockedConnections = info?.Connections ?? 0;
  }
}
