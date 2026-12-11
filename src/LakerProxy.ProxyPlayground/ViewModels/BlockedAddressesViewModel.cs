using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Data;
using Caliburn.Micro;
using LakerProxy.ProxyPlayground.Tools;
using LakerProxy.WebApi;
using LakerProxy.WebApi.Models;

namespace LakerProxy.ProxyPlayground.ViewModels
{
  /// <summary>
  /// The addresses the connected server refuses: blocks made by hand or by the server itself
  /// (repeated login failures, scan rules), with the option to lift one, and the
  /// blocklist feeds with their entries. Blocks made by hand or by a server are stored in the database and shared by all servers; the counters are those of this one server.
  /// </summary>
  public class BlockedAddressesViewModel : Screen
  {
    private readonly LakerProxyApiClient _client;
    private readonly string _title;

    public override string DisplayName
    {
      get { return _title; }
      set { }
    }

    public ObservableCollection<BlockedAddressViewModel> Addresses { get; } = new ObservableCollection<BlockedAddressViewModel>();

    /// <summary>
    /// The blocklist feeds of the server: how many entries, the last download and what they stopped
    /// </summary>
    public ObservableCollection<BlocklistFeedViewModel> Feeds { get; } = new ObservableCollection<BlocklistFeedViewModel>();

    public bool HasFeeds => Feeds.Count > 0;

    private BlockedAddressViewModel _selectedAddress;
    public BlockedAddressViewModel SelectedAddress
    {
      get { return _selectedAddress; }
      set
      {
        if (Equals(value, _selectedAddress)) return;
        // a click on a row puts its address and reason in the input fields, to adjust and
        // block or extend; not when a refresh selects the same address again, that would wipe
        // what was typed meanwhile
        var copy = value != null && value.Address != _selectedAddress?.Address;
        _selectedAddress = value;
        if (copy)
        {
          NewAddress = value.Address;
          NewReason = OwnReason(value);
        }
        NotifyOfPropertyChange();
        NotifyOfPropertyChange(() => CanUnblock);
        NotifyOfPropertyChange(() => CanExtend);
      }
    }

    /// <summary>
    /// How long a new block lasts, and to where Extend moves the end of the selected one
    /// </summary>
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

    private string _newAddress = "";
    /// <summary>
    /// The address to block by hand: an ip address, or a network of any size as "address/prefix"
    /// </summary>
    public string NewAddress
    {
      get { return _newAddress; }
      set
      {
        if (Equals(value, _newAddress)) return;
        _newAddress = value;
        NotifyOfPropertyChange();
        NotifyOfPropertyChange(() => CanAdd);
      }
    }

    /// <summary>
    /// The reason of a block without what the server adds to a block made by hand
    /// ("(blocked from address)"); nothing for a feed entry, its reason is the feed
    /// </summary>
    private static string OwnReason(BlockedAddressViewModel row)
    {
      if (row == null || row.FromFeed)
        return "";

      var reason = (row.Reason ?? "").Trim();
      const string marker = "blocked from ";
      if (reason.StartsWith(marker, StringComparison.Ordinal))
        return "";
      var index = reason.LastIndexOf(" (" + marker, StringComparison.Ordinal);
      if (index >= 0 && reason.EndsWith(")", StringComparison.Ordinal))
        reason = reason.Substring(0, index).Trim();
      return reason;
    }

    private string _newReason = "";
    /// <summary>
    /// Why the address is blocked by hand; empty: "added by hand". Selecting a row puts its
    /// reason here; Extend gives a changed one to the selected block
    /// </summary>
    public string NewReason
    {
      get { return _newReason; }
      set
      {
        if (Equals(value, _newReason)) return;
        _newReason = value;
        NotifyOfPropertyChange();
      }
    }

    private readonly ICollectionView _addressesView;
    private string _filter = "";
    private string[] _filterInclude = Array.Empty<string>();
    private string[] _filterExclude = Array.Empty<string>();

    /// <summary>
    /// Words separated by a space; a row is shown when every word occurs somewhere in it
    /// (address, country, network, source, reason, blocked until), case does not matter.
    /// A word with ! in front must not occur: "!feed" hides every row with "feed" in it.
    /// The same as the filter of the live requests.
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
        _addressesView.Refresh();
      }
    }

    private bool HasFilter => _filterInclude.Length > 0 || _filterExclude.Length > 0;

    private bool IsShown(BlockedAddressViewModel row)
    {
      foreach (var word in _filterInclude)
        if (!row.Contains(word))
          return false;
      foreach (var word in _filterExclude)
        if (row.Contains(word))
          return false;
      return true;
    }

    private string _status = "";
    public string Status
    {
      get { return _status; }
      private set
      {
        if (Equals(value, _status)) return;
        _status = value;
        NotifyOfPropertyChange();
      }
    }

    public BlockedAddressesViewModel(LakerProxyApiClient client, string title)
    {
      _client = client;
      _title = title;
      _selectedBlockDuration = BlockDurations[1];
      _addressesView = CollectionViewSource.GetDefaultView(Addresses);
      _addressesView.Filter = o => IsShown((BlockedAddressViewModel)o);
    }

    protected override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
      await base.OnActivateAsync(cancellationToken);
      SubscribeIpData();
      await Load();
    }

    protected override Task OnDeactivateAsync(bool close, CancellationToken cancellationToken)
    {
      if (close)
        UnsubscribeIpData();
      return base.OnDeactivateAsync(close, cancellationToken);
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
        foreach (var row in Addresses)
          row.Refresh();
        // country and network changed, a row can start or stop matching the filter
        if (HasFilter)
          _addressesView.Refresh();
      });
    }

    public async void Refresh()
    {
      await Load();
    }

    private async Task Load()
    {
      try
      {
        var selected = SelectedAddress?.Address;
        var blocks = await _client.TrafficGetBlocks();

        Addresses.Clear();
        foreach (var block in blocks.Addresses)
          Addresses.Add(new BlockedAddressViewModel(block));
        SelectedAddress = Addresses.FirstOrDefault(a => a.Address == selected);

        Feeds.Clear();
        foreach (var feed in blocks.Feeds)
          Feeds.Add(new BlocklistFeedViewModel(feed));
        NotifyOfPropertyChange(() => HasFeeds);

        var runtime = blocks.Addresses.Count(a => !a.FromFeed);
        Status = $"{runtime} address(es) blocked at runtime, {blocks.Addresses.Count - runtime} feed entries listed; "
                 + $"all feeds together refused {blocks.FeedBlockedRequests} request(s) and {blocks.FeedBlockedConnections} connection(s) since the server started";
      }
      catch (Exception exception)
      {
        Status = exception.Message;
      }
    }

    public async void Unblock()
    {
      var row = SelectedAddress;
      if (row == null)
        return;

      try
      {
        await _client.TrafficUnblock(row.Address);
        await Load();
        Status = $"Unblocked {row.Address}";
      }
      catch (Exception exception)
      {
        App.ShowException("Unblock failed", exception);
      }
    }

    /// <summary>
    /// Blocks the typed address for the chosen duration
    /// </summary>
    public async void Add()
    {
      var address = (NewAddress ?? "").Trim();
      var duration = SelectedBlockDuration;
      if (address.Length == 0 || duration == null)
        return;

      try
      {
        var reason = (NewReason ?? "").Trim();
        var result = await _client.TrafficBlock(address, duration.Minutes, reason.Length > 0 ? reason : "added by hand");
        NewAddress = "";
        NewReason = "";
        await Load();
        Status = $"Blocked {result.Address} for {duration.Name}, {result.DroppedRequests} open request(s) dropped";
      }
      catch (Exception exception)
      {
        App.ShowException("Block failed", exception);
      }
    }

    public bool CanAdd
    {
      get { return !string.IsNullOrWhiteSpace(NewAddress); }
    }

    /// <summary>
    /// Moves the end of the selected block to the chosen duration from now; the counters stay.
    /// With the reason changed the block gets that reason (and counts as made by hand); with
    /// the reason as it was, or empty, it keeps its source and reason. The server never makes
    /// a block shorter.
    /// </summary>
    public async void Extend()
    {
      var row = SelectedAddress;
      var duration = SelectedBlockDuration;
      if (row == null || duration == null || row.FromFeed)
        return;

      try
      {
        var reason = (NewReason ?? "").Trim();
        var changed = reason.Length > 0 && reason != OwnReason(row);
        if (changed)
          await _client.TrafficBlock(row.Address, duration.Minutes, reason);
        else
          await _client.TrafficBlock(row.Address, duration.Minutes, extend: true);
        await Load();
        Status = changed
          ? $"{row.Address} is blocked for at least {duration.Name} from now, reason updated"
          : $"{row.Address} is blocked for at least {duration.Name} from now";
      }
      catch (Exception exception)
      {
        App.ShowException("Extend failed", exception);
      }
    }

    /// <summary>
    /// A feed entry has no end of its own: it stays as long as it is on the feed
    /// </summary>
    public bool CanExtend
    {
      get { return SelectedAddress != null && !SelectedAddress.FromFeed; }
    }

    /// <summary>
    /// A feed entry cannot be lifted: the next refresh of the feed would bring it back
    /// </summary>
    public bool CanUnblock
    {
      get { return SelectedAddress != null && !SelectedAddress.FromFeed; }
    }
  }

  public class BlocklistFeedViewModel
  {
    private readonly BlocklistFeedStatus _feed;

    public BlocklistFeedViewModel(BlocklistFeedStatus feed)
    {
      _feed = feed;
    }

    public string Url => _feed.Url;
    public int Entries => _feed.Entries;
    public long BlockedRequests => _feed.BlockedRequests;
    public long BlockedConnections => _feed.BlockedConnections;
    public DateTime? LastSuccess => _feed.LastSuccess?.ToLocalTime();

    /// <summary>Shown in red: the last download failed, the previous content is still in force</summary>
    public bool HasError => !string.IsNullOrEmpty(_feed.LastError);

    public string State
    {
      get
      {
        if (HasError)
          return _feed.LastSuccess == null ? $"never downloaded: {_feed.LastError}" : $"last download failed: {_feed.LastError}";
        if (_feed.LastSuccess == null)
          return "not downloaded yet";
        return _feed.EntriesListed ? "ok" : "ok, too many entries to list below";
      }
    }
  }

  public class BlockedAddressViewModel : PropertyChangedBase
  {
    private readonly BlockedAddress _block;

    public BlockedAddressViewModel(BlockedAddress block)
    {
      _block = block;
    }

    public string Address => _block.Address;

    /// <summary>
    /// True when the text occurs in one of the columns of the row, case does not matter
    /// </summary>
    public bool Contains(string text)
    {
      return Has(Address, text) || Has(Country, text) || Has(Network, text)
        || Has(Source, text) || Has(Reason, text) || Has(Expires, text);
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
          _ipData = IpToAsn.Lookup(Address);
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

    /// <summary>Who or what blocked: manual, auth-failure or scan</summary>
    public string Source => _block.Source;

    /// <summary>Why, e.g. the request that triggered the block</summary>
    public string Reason => _block.Reason;

    public long BlockedRequests => _block.BlockedRequests;
    public long BlockedConnections => _block.BlockedConnections;

    public DateTime? CreatedAt => _block.CreatedAt?.ToLocalTime();

    /// <summary>Sort value: blocks without an end come last</summary>
    public DateTime ExpiresAt => _block.ExpiresAt?.ToLocalTime() ?? DateTime.MaxValue;

    public bool FromFeed => _block.FromFeed;

    public string Expires
    {
      get
      {
        if (_block.FromFeed)
          return "while on the feed";
        if (_block.ExpiresAt == null)
          return "permanent";
        return _block.ExpiresAt.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
      }
    }
  }
}
