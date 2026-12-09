using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Caliburn.Micro;
using LakerProxy.WebApi;
using LakerProxy.WebApi.Models;

namespace LakerProxy.ProxyPlayground.ViewModels
{
  /// <summary>
  /// The addresses the connected server refuses: blocks made by hand or by the server itself
  /// (repeated login failures, suspicious requests), with the option to lift one, and the
  /// blocklist feeds with their entries. The blocks live in memory of that one server.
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
        _selectedAddress = value;
        NotifyOfPropertyChange();
        NotifyOfPropertyChange(() => CanUnblock);
      }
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
    }

    protected override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
      await base.OnActivateAsync(cancellationToken);
      await Load();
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

  public class BlockedAddressViewModel
  {
    private readonly BlockedAddress _block;

    public BlockedAddressViewModel(BlockedAddress block)
    {
      _block = block;
    }

    public string Address => _block.Address;

    /// <summary>Who or what blocked: manual, auth-failure or suspicious-request</summary>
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
          return "until restart";
        return _block.ExpiresAt.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
      }
    }
  }
}
