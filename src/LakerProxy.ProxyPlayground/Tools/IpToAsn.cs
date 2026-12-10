using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace LakerProxy.ProxyPlayground.Tools
{
  /// <summary>
  /// Who announces a network and from which country: as number, country code and name.
  /// </summary>
  public sealed class IpToAsnEntry
  {
    public uint Asn { get; }
    /// <summary>Two letter country code</summary>
    public string Country { get; }
    public string Name { get; }

    public IpToAsnEntry(uint asn, string country, string name)
    {
      Asn = asn;
      Country = country;
      Name = name;
    }

    /// <summary>"AS15169 GOOGLE"</summary>
    public string Text => $"AS{Asn} {Name}";
  }

  /// <summary>
  /// The ip to asn table of iptoasn.com (public domain), kept in a file on this computer and
  /// searched in memory: owner and country of an address without asking anyone per address.
  /// The file is only downloaded when the user asks for it (Update).
  /// </summary>
  public static class IpToAsn
  {
    public const string DownloadUrl = "https://iptoasn.com/data/ip2asn-combined.tsv.gz";
    public const string WebsiteUrl = "https://iptoasn.com/";

    private static readonly object Sync = new object();
    private static Task _loading;
    private static Table _table;
    private static string _status = "ip data: not downloaded yet";

    /// <summary>Where the downloaded file is kept</summary>
    public static string CachePath { get; } = Path.Combine(
      Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
      AppIdentity.Paths.Publisher,
      AppIdentity.Paths.Application,
      "ip2asn-combined.tsv.gz");

    /// <summary>Raised (on any thread) when the table or the status changed</summary>
    public static event Action Changed;

    /// <summary>One line for the user: what is loaded, or what is going on</summary>
    public static string Status => Volatile.Read(ref _status);

    /// <summary>Changes with every table loaded, to notice that a kept lookup is out of date</summary>
    public static object Version => Volatile.Read(ref _table);

    /// <summary>
    /// Reads the file kept on this computer, once, in the background. Without a file nothing
    /// is known until the user updates.
    /// </summary>
    public static void EnsureLoaded()
    {
      lock (Sync)
      {
        if (_loading != null)
          return;
        _loading = Task.Run(LoadCache);
      }
    }

    private static void LoadCache()
    {
      try
      {
        if (!File.Exists(CachePath))
          return;
        SetStatus("ip data: loading...");
        Use(Table.Read(CachePath), File.GetLastWriteTime(CachePath));
      }
      catch (Exception exception)
      {
        SetStatus($"ip data: cannot read {CachePath}: {exception.Message}");
      }
    }

    /// <summary>
    /// Downloads the table again and puts it to use. The file on this computer is only
    /// replaced by a download that could be read; a failure leaves the table as it was.
    /// </summary>
    public static async Task Update(CancellationToken cancellationToken = default)
    {
      var previous = Status;
      var temp = CachePath + ".download";
      try
      {
        SetStatus("ip data: downloading...");
        Directory.CreateDirectory(Path.GetDirectoryName(CachePath));

        using (var http = new HttpClient() { Timeout = TimeSpan.FromMinutes(5) })
        {
          http.DefaultRequestHeaders.UserAgent.ParseAdd("LakerProxyManager");
          using var response = await http.GetAsync(DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
          response.EnsureSuccessStatusCode();
          using var file = File.Create(temp);
          await response.Content.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
        }

        var table = await Task.Run(() => Table.Read(temp), cancellationToken).ConfigureAwait(false);
        if (table.Count == 0)
          throw new InvalidDataException("the downloaded file holds no networks");

        File.Move(temp, CachePath, true);
        Use(table, File.GetLastWriteTime(CachePath));
      }
      catch
      {
        try { File.Delete(temp); } catch { }
        SetStatus(previous);
        throw;
      }
    }

    /// <summary>Opens the website of the table in the browser of the user</summary>
    public static void OpenWebsite()
    {
      System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(WebsiteUrl) { UseShellExecute = true });
    }

    private static void Use(Table table, DateTime downloadedAt)
    {
      Volatile.Write(ref _table, table);
      SetStatus($"ip data: {table.Count:N0} networks, downloaded {downloadedAt:yyyy-MM-dd HH:mm}");
    }

    private static void SetStatus(string status)
    {
      Volatile.Write(ref _status, status);
      Changed?.Invoke();
    }

    /// <summary>
    /// The network an address belongs to; also takes "address/prefix" (the first address
    /// decides). Null when nothing is loaded, the text is no address or nobody announces it.
    /// </summary>
    public static IpToAsnEntry Lookup(string addressOrNetwork)
    {
      var table = Volatile.Read(ref _table);
      if (table == null || string.IsNullOrEmpty(addressOrNetwork))
        return null;

      var text = addressOrNetwork.Trim();
      var slash = text.IndexOf('/');
      if (slash >= 0)
        text = text.Substring(0, slash);
      if (!IPAddress.TryParse(text, out var address))
        return null;
      if (address.IsIPv4MappedToIPv6)
        address = address.MapToIPv4();

      return table.Find(address);
    }

    private sealed class Table
    {
      private readonly (uint Start, uint End, IpToAsnEntry Entry)[] _ipv4;
      private readonly (UInt128 Start, UInt128 End, IpToAsnEntry Entry)[] _ipv6;

      public int Count => _ipv4.Length + _ipv6.Length;

      private Table((uint, uint, IpToAsnEntry)[] ipv4, (UInt128, UInt128, IpToAsnEntry)[] ipv6)
      {
        _ipv4 = ipv4;
        _ipv6 = ipv6;
      }

      /// <summary>
      /// Lines of "first address, last address, as number, country code, as name", separated
      /// by tabs. As number 0 is address space nobody announces: left out.
      /// </summary>
      public static Table Read(string path)
      {
        var ipv4 = new List<(uint Start, uint End, IpToAsnEntry Entry)>();
        var ipv6 = new List<(UInt128 Start, UInt128 End, IpToAsnEntry Entry)>();
        // the same network owner comes back on many lines: one object each
        var entries = new Dictionary<(uint, string), IpToAsnEntry>();

        using (var file = File.OpenRead(path))
        using (var gzip = new GZipStream(file, CompressionMode.Decompress))
        using (var reader = new StreamReader(gzip))
        {
          string line;
          while ((line = reader.ReadLine()) != null)
          {
            var parts = line.Split('\t');
            if (parts.Length < 5)
              continue;
            if (!uint.TryParse(parts[2], out var asn) || asn == 0)
              continue;
            if (!IPAddress.TryParse(parts[0], out var start) || !IPAddress.TryParse(parts[1], out var end))
              continue;
            if (start.AddressFamily != end.AddressFamily)
              continue;

            var country = parts[3] == "None" ? "" : parts[3];
            if (!entries.TryGetValue((asn, country), out var entry))
              entries[(asn, country)] = entry = new IpToAsnEntry(asn, country, parts[4]);

            if (start.AddressFamily == AddressFamily.InterNetwork)
              ipv4.Add((ToUInt32(start), ToUInt32(end), entry));
            else if (start.AddressFamily == AddressFamily.InterNetworkV6)
              ipv6.Add((ToUInt128(start), ToUInt128(end), entry));
          }
        }

        ipv4.Sort((a, b) => a.Start.CompareTo(b.Start));
        ipv6.Sort((a, b) => a.Start.CompareTo(b.Start));
        return new Table(ipv4.ToArray(), ipv6.ToArray());
      }

      public IpToAsnEntry Find(IPAddress address)
      {
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
          var value = ToUInt32(address);
          // the last network that starts at or before the address
          int low = 0, high = _ipv4.Length - 1, found = -1;
          while (low <= high)
          {
            var middle = low + (high - low) / 2;
            if (_ipv4[middle].Start <= value)
            {
              found = middle;
              low = middle + 1;
            }
            else
            {
              high = middle - 1;
            }
          }
          return found >= 0 && value <= _ipv4[found].End ? _ipv4[found].Entry : null;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
          var value = ToUInt128(address);
          int low = 0, high = _ipv6.Length - 1, found = -1;
          while (low <= high)
          {
            var middle = low + (high - low) / 2;
            if (_ipv6[middle].Start <= value)
            {
              found = middle;
              low = middle + 1;
            }
            else
            {
              high = middle - 1;
            }
          }
          return found >= 0 && value <= _ipv6[found].End ? _ipv6[found].Entry : null;
        }

        return null;
      }

      private static uint ToUInt32(IPAddress address)
      {
        Span<byte> bytes = stackalloc byte[4];
        address.TryWriteBytes(bytes, out _);
        return BinaryPrimitives.ReadUInt32BigEndian(bytes);
      }

      private static UInt128 ToUInt128(IPAddress address)
      {
        Span<byte> bytes = stackalloc byte[16];
        address.TryWriteBytes(bytes, out _);
        return BinaryPrimitives.ReadUInt128BigEndian(bytes);
      }
    }
  }
}
