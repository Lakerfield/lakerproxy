using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using Caliburn.Micro;
using LakerProxy.ProxyPlayground.Tools;
using LakerProxy.WebApi;
using LakerProxy.WebApi.Models;

namespace LakerProxy.ProxyPlayground.ViewModels
{
  /// <summary>
  /// Live view of the requests on the connected server, for one website or for all of them:
  /// the requests in progress and the ones that just ended, newest on top, fed by the request
  /// stream of the server. An address can be blocked from here.
  /// </summary>
  public class OpenRequestsViewModel : Screen
  {
    private const int MaxPendingWhilePaused = 20_000;
    private static readonly TimeSpan UiInterval = TimeSpan.FromMilliseconds(250);

    private readonly LakerProxyApiClient _client;
    private readonly string _websiteId;
    private readonly string _title;
    private readonly string _serverName;

    // the stream is read on a background thread; the timer moves its events to the grid in
    // batches, so a busy server does not flood the dispatcher with one call per request
    private readonly ConcurrentQueue<RequestEvent> _pending = new ConcurrentQueue<RequestEvent>();
    private readonly Dictionary<long, OpenRequestViewModel> _rowsById = new Dictionary<long, OpenRequestViewModel>();
    private readonly ICollectionView _requestsView;
    private readonly DispatcherTimer _timer;
    private CancellationTokenSource _cts;

    // ids seen since the stream (re)connected, until its "live" event: what is still shown as
    // open but is not among them ended while the stream was away
    private HashSet<long> _snapshotIds;
    private TimeSpan _serverClockOffset;
    private int _tick;

    public override string DisplayName
    {
      get { return _title; }
      set { }
    }

    public ObservableCollection<OpenRequestViewModel> Requests { get; } = new ObservableCollection<OpenRequestViewModel>();

    private OpenRequestViewModel _selectedRequest;
    public OpenRequestViewModel SelectedRequest
    {
      get { return _selectedRequest; }
      set
      {
        if (Equals(value, _selectedRequest)) return;
        _selectedRequest = value;
        NotifyOfPropertyChange();
        NotifyOfPropertyChange(() => CanBlock);
        NotifyOfPropertyChange(() => CanBlockSubnet);
      }
    }

    private bool _activeOnly;
    public bool ActiveOnly
    {
      get { return _activeOnly; }
      set
      {
        if (Equals(value, _activeOnly)) return;
        _activeOnly = value;
        NotifyOfPropertyChange();
        _requestsView.Refresh();
      }
    }

    private bool _showManagerRequests;
    /// <summary>
    /// Off by default: the manager's own polling of the traffic api (once per second while the
    /// traffic view is on, plus this stream) would flood the list. While off those requests are
    /// not kept, so switching it on shows them from then on.
    /// </summary>
    public bool ShowManagerRequests
    {
      get { return _showManagerRequests; }
      set
      {
        if (Equals(value, _showManagerRequests)) return;
        _showManagerRequests = value;
        NotifyOfPropertyChange();
      }
    }

    private string _filter = "";
    private string[] _filterInclude = Array.Empty<string>();
    private string[] _filterExclude = Array.Empty<string>();

    /// <summary>
    /// Words separated by a space; a row is shown when every word occurs somewhere in it
    /// (address, country, network, status, host, method, path, ...), case does not matter.
    /// A word with ! in front must not occur: "!bot" hides every row with "bot" in it.
    /// Rows that are hidden are still kept, so clearing the filter shows them again.
    /// </summary>
    public string Filter
    {
      get { return _filter; }
      set
      {
        value = value ?? "";
        if (Equals(value, _filter)) return;
        _filter = value;

        var words = value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        _filterInclude = words.Where(w => w[0] != '!').ToArray();
        // a lone "!" is someone still typing: it hides nothing
        _filterExclude = words.Where(w => w[0] == '!' && w.Length > 1).Select(w => w.Substring(1)).ToArray();

        NotifyOfPropertyChange();
        _requestsView.Refresh();
      }
    }

    private bool HasFilter => _filterInclude.Length > 0 || _filterExclude.Length > 0;

    private bool IsShown(OpenRequestViewModel row)
    {
      if (ActiveOnly && !row.IsActive)
        return false;

      foreach (var word in _filterInclude)
        if (!row.Contains(word))
          return false;
      foreach (var word in _filterExclude)
        if (row.Contains(word))
          return false;
      return true;
    }

    /// <summary>How many requests the list keeps, to choose from</summary>
    public int[] MaxRowsOptions { get; } = { 100, 500, 1000, 2000, 5000, 10000 };

    private int _maxRows = 1000;
    /// <summary>
    /// The list drops its oldest ended requests above this number; requests that are still
    /// open always stay. Rows hidden by the filter count as well.
    /// </summary>
    public int MaxRows
    {
      get { return _maxRows; }
      set
      {
        if (value == _maxRows || value <= 0) return;
        _maxRows = value;
        NotifyOfPropertyChange();
        Trim();
      }
    }

    private static bool IsManagerRequest(OpenRequest request)
    {
      return request.Path != null && request.Path.StartsWith("/api/v1/traffic", StringComparison.OrdinalIgnoreCase);
    }

    private bool _paused;
    /// <summary>
    /// While paused the events are kept and the grid stands still, to read or select a row
    /// </summary>
    public bool Paused
    {
      get { return _paused; }
      set
      {
        if (Equals(value, _paused)) return;
        _paused = value;
        NotifyOfPropertyChange();
      }
    }

    public BlockDuration[] BlockDurations { get; } =
    {
      new BlockDuration("1 hour", 60),
      new BlockDuration("1 day", 24 * 60),
      new BlockDuration("1 week", 7 * 24 * 60),
      new BlockDuration("permanent", 0),
    };

    private BlockDuration _selectedBlockDuration;
    public BlockDuration SelectedBlockDuration
    {
      get { return _selectedBlockDuration; }
      set
      {
        if (Equals(value, _selectedBlockDuration)) return;
        _selectedBlockDuration = value;
        NotifyOfPropertyChange();
      }
    }

    private string _connectionStatus = "";
    public string ConnectionStatus
    {
      get { return _connectionStatus; }
      set
      {
        if (Equals(value, _connectionStatus)) return;
        _connectionStatus = value;
        NotifyOfPropertyChange();
      }
    }

    private string _summary = "";
    public string Summary
    {
      get { return _summary; }
      private set
      {
        if (Equals(value, _summary)) return;
        _summary = value;
        NotifyOfPropertyChange();
      }
    }

    /// <param name="websiteId">null or empty: the requests of all websites</param>
    public OpenRequestsViewModel(LakerProxyApiClient client, string websiteId, string title, string serverName)
    {
      _client = client;
      _websiteId = websiteId;
      _title = title;
      _serverName = serverName;
      _selectedBlockDuration = BlockDurations[0];

      _requestsView = CollectionViewSource.GetDefaultView(Requests);
      _requestsView.Filter = o => IsShown((OpenRequestViewModel)o);

      _timer = new DispatcherTimer() { Interval = UiInterval };
      _timer.Tick += (_, _) => OnTimer();
    }

    protected override Task OnActivateAsync(CancellationToken cancellationToken)
    {
      if (_cts == null)
      {
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _ = Task.Run(() => ReadLoop(ct), ct);
        _timer.Start();
      }
      SubscribeIpData();
      return base.OnActivateAsync(cancellationToken);
    }

    private bool _ipDataSubscribed;
    private bool _updatingIpData;

    /// <summary>What ip data (owner and country per address) is loaded, see IpToAsn</summary>
    public string IpDataStatus => IpToAsn.Status;

    public bool CanUpdateIpData => !_updatingIpData;

    /// <summary>
    /// Downloads the ip data again; the only moment the manager fetches it
    /// </summary>
    public async void UpdateIpData()
    {
      if (_updatingIpData)
        return;
      _updatingIpData = true;
      NotifyOfPropertyChange(() => CanUpdateIpData);
      try
      {
        await IpToAsn.Update();
      }
      catch (Exception exception)
      {
        App.ShowException("Download of the ip data failed", exception);
      }
      finally
      {
        _updatingIpData = false;
        NotifyOfPropertyChange(() => CanUpdateIpData);
      }
    }

    public void OpenIpDataSite()
    {
      try
      {
        IpToAsn.OpenWebsite();
      }
      catch (Exception exception)
      {
        App.ShowException("Cannot open the website", exception);
      }
    }

    private void SubscribeIpData()
    {
      if (_ipDataSubscribed)
        return;
      _ipDataSubscribed = true;
      IpToAsn.Changed += OnIpDataChanged;
      // reads the file kept on this computer, never downloads
      IpToAsn.EnsureLoaded();
    }

    private void UnsubscribeIpData()
    {
      if (!_ipDataSubscribed)
        return;
      _ipDataSubscribed = false;
      IpToAsn.Changed -= OnIpDataChanged;
    }

    // comes from the thread that loaded the ip data
    private void OnIpDataChanged()
    {
      Execute.BeginOnUIThread(() =>
      {
        NotifyOfPropertyChange(() => IpDataStatus);
        foreach (var row in Requests)
          row.Refresh();
      });
    }

    protected override Task OnDeactivateAsync(bool close, CancellationToken cancellationToken)
    {
      if (close)
      {
        _cts?.Cancel();
        _cts = null;
        _timer.Stop();
        UnsubscribeIpData();
      }
      return base.OnDeactivateAsync(close, cancellationToken);
    }

    private async Task ReadLoop(CancellationToken ct)
    {
      var backoff = TimeSpan.FromSeconds(1);
      while (!ct.IsCancellationRequested)
      {
        try
        {
          ConnectionStatus = "Connecting...";
          // a marker of our own in the queue: everything after it belongs to the new connection
          await foreach (var requestEvent in _client.TrafficRequestStream(_websiteId, () => _pending.Enqueue(new RequestEvent() { Type = Connected }), ct))
          {
            backoff = TimeSpan.FromSeconds(1);
            _pending.Enqueue(requestEvent);
          }
          ConnectionStatus = "Stream closed by server, reconnecting...";
        }
        catch (OperationCanceledException)
        {
          break;
        }
        catch (Exception exception)
        {
          ConnectionStatus = $"Connection lost: {exception.Message} (retry in {backoff.TotalSeconds:0}s)";
        }

        try
        {
          await Task.Delay(backoff, ct);
        }
        catch (OperationCanceledException)
        {
          break;
        }
        backoff = TimeSpan.FromSeconds(Math.Min(backoff.TotalSeconds * 2, 30));
      }
      ConnectionStatus = "Stopped";
    }

    private const string Connected = "connected";

    private void OnTimer()
    {
      // a pause that is forgotten must not collect events without end
      if (Paused && _pending.Count > MaxPendingWhilePaused)
        Paused = false;
      if (Paused)
        return;

      var changed = false;
      while (_pending.TryDequeue(out var requestEvent))
      {
        Apply(requestEvent);
        changed = true;
      }

      if (changed)
      {
        Trim();
        // rows that ended have to leave the "active only" view, and a row whose status
        // changed can start or stop matching the filter
        if (ActiveOnly || HasFilter)
          _requestsView.Refresh();
      }

      // once per second: the running durations and the totals
      if (++_tick % 4 == 0 || changed)
      {
        var now = DateTime.UtcNow + _serverClockOffset;
        var active = 0;
        var webSockets = 0;
        var addresses = new HashSet<string>();
        foreach (var row in Requests)
        {
          if (!row.IsActive)
            continue;
          row.Tick(now);
          active++;
          if (row.IsWebSocket)
            webSockets++;
          addresses.Add(row.RemoteIp);
        }
        Summary = $"{active} open ({webSockets} websocket), {addresses.Count} address(es), {Requests.Count - active} ended";
      }
    }

    private void Apply(RequestEvent requestEvent)
    {
      switch (requestEvent.Type)
      {
        case Connected:
          _snapshotIds = new HashSet<long>();
          ConnectionStatus = "Connected";
          return;

        case RequestEvent.TypeLive:
          _serverClockOffset = requestEvent.Timestamp - DateTime.UtcNow;
          if (_snapshotIds != null)
          {
            foreach (var row in Requests)
            {
              if (row.IsActive && !_snapshotIds.Contains(row.Id))
                row.EndUnknown(requestEvent.Timestamp);
            }
            _snapshotIds = null;
          }
          ConnectionStatus = "Live";
          return;

        case RequestEvent.TypeStart:
          if (requestEvent.Request == null)
            return;
          _snapshotIds?.Add(requestEvent.Request.Id);
          if (!ShowManagerRequests && IsManagerRequest(requestEvent.Request))
            return;
          FindOrAdd(requestEvent.Request);
          return;

        case RequestEvent.TypeEnd:
          if (requestEvent.Request == null)
            return;
          // a hidden request that is on screen anyway (the option was on when it started) still ends
          if (!ShowManagerRequests && IsManagerRequest(requestEvent.Request) && !_rowsById.ContainsKey(requestEvent.Request.Id))
            return;
          // also when the start was never seen (it fell before this stream)
          FindOrAdd(requestEvent.Request).End(requestEvent);
          return;
      }
    }

    private OpenRequestViewModel FindOrAdd(OpenRequest request)
    {
      if (_rowsById.TryGetValue(request.Id, out var row))
      {
        if (row.IsSame(request))
          return row;
        // the server restarted and counts from one again: the old row is history
        if (row.IsActive)
          row.EndUnknown(request.StartedAt);
      }

      row = new OpenRequestViewModel(request);
      _rowsById[request.Id] = row;
      Requests.Insert(0, row);
      return row;
    }

    /// <summary>
    /// Keeps the list at its maximum by dropping the oldest ended requests; open requests stay
    /// </summary>
    private void Trim()
    {
      for (var i = Requests.Count - 1; i >= 0 && Requests.Count > MaxRows; i--)
      {
        var row = Requests[i];
        if (row.IsActive)
          continue;
        Requests.RemoveAt(i);
        if (_rowsById.TryGetValue(row.Id, out var known) && ReferenceEquals(known, row))
          _rowsById.Remove(row.Id);
      }
    }

    /// <summary>
    /// Removes the ended requests from the list
    /// </summary>
    public void Clear()
    {
      for (var i = Requests.Count - 1; i >= 0; i--)
      {
        var row = Requests[i];
        if (row.IsActive)
          continue;
        Requests.RemoveAt(i);
        if (_rowsById.TryGetValue(row.Id, out var known) && ReferenceEquals(known, row))
          _rowsById.Remove(row.Id);
      }
    }


    public void Block()
    {
      BlockSelected(subnet: false);
    }

    /// <summary>
    /// Blocks the whole network of the selected address, the /24 of an ipv4 address or the /48
    /// of an ipv6 address: scans often come from the whole block
    /// </summary>
    public void BlockSubnet()
    {
      BlockSelected(subnet: true);
    }

    public bool CanBlockSubnet
    {
      get { return CanBlock && SubnetOf(SelectedRequest.RemoteIp) != null; }
    }

    /// <summary>
    /// The network a subnet block covers, as the server writes it: "a.b.c.0/24" for an ipv4
    /// address, "prefix::/48" for an ipv6 address; null when it is not an address
    /// </summary>
    private static string SubnetOf(string address)
    {
      if (!System.Net.IPAddress.TryParse(address ?? "", out var ip))
        return null;
      if (ip.IsIPv4MappedToIPv6)
        ip = ip.MapToIPv4();
      var bytes = ip.GetAddressBytes();
      var networkBytes = bytes.Length == 4 ? 3 : 6;
      Array.Clear(bytes, networkBytes, bytes.Length - networkBytes);
      return $"{new System.Net.IPAddress(bytes)}/{networkBytes * 8}";
    }

    private async void BlockSelected(bool subnet)
    {
      var row = SelectedRequest;
      var duration = SelectedBlockDuration;
      if (row == null || duration == null)
        return;

      var address = row.RemoteIp;
      var network = subnet ? SubnetOf(address) : null;
      if (subnet && network == null)
        return;

      var target = subnet ? network : address;
      var open = Requests.Count(r => r.IsActive && (subnet ? SubnetOf(r.RemoteIp) == network : r.RemoteIp == address));
      var question = $"Block {target} for {duration.Name}?{Environment.NewLine}{Environment.NewLine}"
                     + (subnet
                       ? $"The server refuses every request from every address in this network, on all websites, and drops its {open} open request(s) shown here."
                       : $"The server refuses every request from this address, on all websites, and drops its {open} open request(s) shown here. "
                         + "An ipv6 address blocks its whole /64 network.");
      if (MessageBox.Show(question, subnet ? "Block network" : "Block address", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        return;

      try
      {
        // the reason in the list of blocked addresses: the request that was selected here
        var result = await _client.TrafficBlock(address, duration.Minutes, $"{row.Method} {row.Host}{row.Path}", subnet);
        ConnectionStatus = $"Blocked {result.Address}, {result.DroppedRequests} open request(s) dropped";
      }
      catch (Exception exception)
      {
        App.ShowException("Block failed", exception);
      }
    }

    public bool CanBlock
    {
      get { return SelectedRequest != null && !string.IsNullOrEmpty(SelectedRequest.RemoteIp); }
    }

    /// <summary>
    /// The blocks in force on the server, in their own window; a block is lifted there
    /// </summary>
    public async void BlockedAddresses()
    {
      var windowManager = IoC.Get<IWindowManager>();
      await windowManager.ShowWindowAsync(new BlockedAddressesViewModel(_client, $"Blocked addresses on {_serverName}"));
    }
  }

  public class BlockDuration
  {
    public string Name { get; }
    /// <summary>Zero: without an end</summary>
    public int Minutes { get; }

    public BlockDuration(string name, int minutes)
    {
      Name = name;
      Minutes = minutes;
    }

    public override string ToString()
    {
      return Name;
    }
  }

  public class OpenRequestViewModel : PropertyChangedBase
  {
    private OpenRequest _request;
    private DateTime _now;
    private DateTime? _endedAt;
    private string _status = "open";

    public OpenRequestViewModel(OpenRequest request)
    {
      _request = request;
      _now = request.StartedAt;
    }

    public long Id => _request.Id;
    public string RemoteIp => _request.RemoteIp;

    /// <summary>
    /// True when the text occurs in one of the columns of the row, case does not matter
    /// </summary>
    public bool Contains(string text)
    {
      return Has(RemoteIp, text) || Has(Host, text) || Has(Path, text) || Has(Status, text)
        || Has(Method, text) || Has(Country, text) || Has(Network, text)
        || Has(Scheme, text) || Has(Protocol, text) || Has(Kind, text);
    }

    private static bool Has(string value, string text)
    {
      return value != null && value.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    // owner and country of the address, from the ip data on this computer (see IpToAsn);
    // looked up again when other ip data was loaded
    private object _ipDataVersion;
    private IpToAsnEntry _ipData;
    private IpToAsnEntry IpData
    {
      get
      {
        var version = IpToAsn.Version;
        if (!ReferenceEquals(version, _ipDataVersion))
        {
          _ipData = IpToAsn.Lookup(RemoteIp);
          _ipDataVersion = version;
        }
        return _ipData;
      }
    }

    /// <summary>Two letter country code; empty without ip data or for an unknown address</summary>
    public string Country => IpData?.Country ?? "";

    /// <summary>"AS15169 GOOGLE - Google LLC"; empty without ip data or for an unknown address</summary>
    public string Network => IpData?.Text ?? "";

    /// <summary>Sort value of the network column</summary>
    public long Asn => IpData?.Asn ?? 0;
    public string Host => _request.Host;
    public bool IsWebSocket => _request.WebSocket;
    public string Kind => _request.WebSocket ? "websocket" : "http";
    public string Scheme => _request.Https ? "https" : "http";
    public string Protocol => _request.Protocol;
    public string Method => _request.Method;
    public string Path => _request.Path;
    public DateTime StartedAt => _request.StartedAt.ToLocalTime();

    public bool IsActive => _endedAt == null;

    /// <summary>"open", the response status code, "dropped" or "?" when the end was missed</summary>
    public string Status => _status;

    /// <summary>Status 400 and up, or a dropped connection: shown in red</summary>
    public bool IsError { get; private set; }

    public double Seconds => Math.Max(0, ((_endedAt ?? _now) - _request.StartedAt).TotalSeconds);
    public long BytesIn => _request.BytesIn;
    public long BytesOut => _request.BytesOut;

    public string Duration
    {
      get
      {
        var duration = TimeSpan.FromSeconds(Seconds);
        if (duration.TotalHours >= 1)
          return $"{(int)duration.TotalHours}:{duration.Minutes:00}:{duration.Seconds:00}";
        if (duration.TotalSeconds >= 10)
          return $"{duration.Minutes}:{duration.Seconds:00}";
        return $"{duration.TotalSeconds:0.00}s";
      }
    }

    public string BytesInText => _request.BytesIn > 0 ? ByteFormat.Format(_request.BytesIn) : "";
    public string BytesOutText => _request.BytesOut > 0 ? ByteFormat.Format(_request.BytesOut) : "";

    public bool IsSame(OpenRequest request)
    {
      return request.StartedAt == _request.StartedAt && request.RemoteIp == _request.RemoteIp;
    }

    /// <summary>
    /// Running duration of an open request; now is on the clock of the server
    /// </summary>
    public void Tick(DateTime now)
    {
      _now = now;
      NotifyOfPropertyChange(() => Seconds);
      NotifyOfPropertyChange(() => Duration);
    }

    public void End(RequestEvent requestEvent)
    {
      // the end carries the final byte counts
      _request = requestEvent.Request;
      _endedAt = requestEvent.Timestamp;
      _status = requestEvent.Aborted ? $"dropped ({requestEvent.StatusCode})" : requestEvent.StatusCode.ToString();
      IsError = requestEvent.Aborted || requestEvent.StatusCode >= 400;
      NotifyEnded();
    }

    /// <summary>
    /// The request ended while the stream was away
    /// </summary>
    public void EndUnknown(DateTime timestamp)
    {
      _endedAt = timestamp;
      _status = "?";
      NotifyEnded();
    }

    private void NotifyEnded()
    {
      NotifyOfPropertyChange(() => IsActive);
      NotifyOfPropertyChange(() => Status);
      NotifyOfPropertyChange(() => IsError);
      NotifyOfPropertyChange(() => Seconds);
      NotifyOfPropertyChange(() => Duration);
      NotifyOfPropertyChange(() => BytesIn);
      NotifyOfPropertyChange(() => BytesOut);
      NotifyOfPropertyChange(() => BytesInText);
      NotifyOfPropertyChange(() => BytesOutText);
    }
  }
}
