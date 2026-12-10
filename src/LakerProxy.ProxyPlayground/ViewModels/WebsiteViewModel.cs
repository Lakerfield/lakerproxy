using System;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Caliburn.Micro;
using LakerProxy.ProxyPlayground.Tools;
using LakerProxy.ProxyPlayground.Tools.DnsCheck;
using LakerProxy.WebApi;
using LakerProxy.WebApi.Models;
using Entity = LakerProxy.WebApi.Models.Website;

namespace LakerProxy.ProxyPlayground.ViewModels
{
  public class WebsiteViewModel : Screen
  {
    public override string DisplayName
    {
      get { return typeof(Entity).Name; }
      set { }
    }

    private Entity _entity;
    public Entity Entity
    {
      get { return _entity; }
      set
      {
        _entity = value;
        NotifyOfPropertyChange();
      }
    }

    public WebsiteViewModel(Entity entity)
    {
      Entity = entity;
    }

    public WebsiteViewModel Clone()
    {
      return new WebsiteViewModel(Entity.Clone())
      {
        DnsV4 = DnsV4,
        DnsV6 = DnsV6,
        Dnssec = Dnssec,
        Acme = Acme,
      };
    }

    /// <summary>
    /// Set by WebsitesViewModel when the editor opens; enables the dns check button
    /// </summary>
    private LakerProxyApiClient _client;
    public LakerProxyApiClient Client
    {
      get { return _client; }
      set
      {
        _client = value;
        NotifyOfPropertyChange();
        NotifyOfPropertyChange(() => CanCheckDns);
      }
    }

    // editor bindings: the entity itself raises no change notifications, so the fields that
    // drive the visibility of other parts of the editor go through the view model

    public string Hostname
    {
      get { return Entity.Hostname; }
      set
      {
        Entity.Hostname = value;
        NotifyOfPropertyChange();
        NotifyOfPropertyChange(() => DnsCnameName);
        NotifyOfPropertyChange(() => CanCopyDnsName);
        NotifyOfPropertyChange(() => CanCheckDns);
      }
    }

    public WebsiteKind Kind
    {
      get { return Entity.Kind; }
      set
      {
        Entity.Kind = value;
        NotifyOfPropertyChange();
        NotifyOfPropertyChange(() => ShowDestinationProtocol);
        NotifyOfPropertyChange(() => ShowFilterDestination);
      }
    }

    public FilterKind Filter
    {
      get { return Entity.Filter; }
      set
      {
        Entity.Filter = value;
        NotifyOfPropertyChange();
        NotifyOfPropertyChange(() => ShowFilterAcl);
        NotifyOfPropertyChange(() => ShowFilterDestination);
      }
    }

    public bool ShowFilterAcl => Entity.Filter is FilterKind.AllowAcl or FilterKind.BlockAcl or FilterKind.AllowAclRedirect or FilterKind.BlockAclRedirect;

    /// <summary>
    /// The redirect target is used by the redirecting filters and by the FilterRedirect kind
    /// </summary>
    public bool ShowFilterDestination => Entity.Filter is FilterKind.AllowAclRedirect or FilterKind.BlockAclRedirect
                                         || Entity.Kind is WebsiteKind.FilterRedirect;

    public CertificateScope Scope
    {
      get { return Entity.Scope; }
      set
      {
        Entity.Scope = value;
        NotifyOfPropertyChange();
        NotifyOfPropertyChange(() => HasCertificate);
        NotifyOfPropertyChange(() => ShowDnsCname);
      }
    }

    /// <summary>
    /// Protocol and certificate acceptance only matter when requests are forwarded
    /// </summary>
    public bool ShowDestinationProtocol => Entity.Kind is WebsiteKind.Forward or WebsiteKind.ForwardWithOriginalHostHeader;

    /// <summary>
    /// Force renew only makes sense when a certificate is requested
    /// </summary>
    public bool HasCertificate => Entity.Scope is CertificateScope.SingleDomain or CertificateScope.Wildcard or CertificateScope.WildcardWithApex or CertificateScope.DomainWithWww;

    /// <summary>
    /// Wildcard certificates are validated with dns-01, which needs the CNAME delegation
    /// </summary>
    public bool ShowDnsCname => Entity.Scope is CertificateScope.Wildcard or CertificateScope.WildcardWithApex;

    /// <summary>
    /// Tags as one space separated string for the editor and the grid column.
    /// The setter assigns a new list so a cloned entity never shares the list with the original.
    /// </summary>
    public string TagsText
    {
      get { return string.Join(" ", Entity.Tags); }
      set
      {
        Entity.Tags = Entity.NormalizeTags(value);
        NotifyOfPropertyChange();
      }
    }

    /// <summary>
    /// Codes of the scan rules this website opts out of, as one space separated string.
    /// The setter assigns a new list so a cloned entity never shares the list with the original.
    /// </summary>
    public string ScanRulesSkippedText
    {
      get { return string.Join(" ", Entity.ScanRulesSkipped); }
      set
      {
        Entity.ScanRulesSkipped = Entity.NormalizeTags(value);
        NotifyOfPropertyChange();
      }
    }


    /// <summary>
    /// Grid column: the destination protocol, empty for kinds that do not forward requests
    /// </summary>
    public string ProtocolInfo => ShowDestinationProtocol ? Converters.EnumDisplay.GetName(Entity.DestinationProtocol) : "";

    /// <summary>
    /// Grid highlight: only meaningful while requests are forwarded
    /// </summary>
    public bool AcceptsAnyCertificate => ShowDestinationProtocol && Entity.DestinationAcceptAnyCertificate;

    /// <summary>
    /// Grid column: the filter kind followed by the number of resolved acl entries, e.g. "Allow acl (3)"
    /// </summary>
    public string FilterInfo
    {
      get
      {
        var text = Converters.EnumDisplay.GetName(Entity.Filter);
        var count = Entity.FilterAclResolved.Count;
        return count > 0 ? $"{text} ({count})" : text;
      }
    }

    /// <summary>
    /// Grid tooltip: the acl as entered and, when it references acl lists, the addresses
    /// those lists currently resolve to
    /// </summary>
    public string FilterAclToolTip
    {
      get
      {
        var acl = Entity.FilterAcl;
        if (acl.Count == 0)
          return "";
        var text = string.Join(Environment.NewLine, acl);
        if (acl.Any(a => AclLabel.TryParse(a, out _)))
          text += Environment.NewLine + Environment.NewLine + "resolved:" + Environment.NewLine + string.Join(Environment.NewLine, Entity.FilterAclResolved);
        return text;
      }
    }

    // DNS check results per address family; filled by WebsitesViewModel.CheckDns,
    // null until a check has run
    private DnsCheckResult _dnsV4;
    public DnsCheckResult DnsV4
    {
      get { return _dnsV4; }
      set
      {
        _dnsV4 = value;
        NotifyOfPropertyChange();
        NotifyOfPropertyChange(() => DnsV4Info);
        NotifyOfPropertyChange(() => DnsV4ToolTip);
      }
    }

    private DnsCheckResult _dnsV6;
    public DnsCheckResult DnsV6
    {
      get { return _dnsV6; }
      set
      {
        _dnsV6 = value;
        NotifyOfPropertyChange();
        NotifyOfPropertyChange(() => DnsV6Info);
        NotifyOfPropertyChange(() => DnsV6ToolTip);
      }
    }

    private DnssecCheckResult _dnssec;
    public DnssecCheckResult Dnssec
    {
      get { return _dnssec; }
      set
      {
        _dnssec = value;
        NotifyOfPropertyChange();
        NotifyOfPropertyChange(() => DnssecInfo);
        NotifyOfPropertyChange(() => DnssecToolTip);
      }
    }

    // dns-01 delegation check, only shown in the editor
    private AcmeCnameCheckResult _acme;
    public AcmeCnameCheckResult Acme
    {
      get { return _acme; }
      set
      {
        _acme = value;
        NotifyOfPropertyChange();
        NotifyOfPropertyChange(() => AcmeInfo);
        NotifyOfPropertyChange(() => AcmeToolTip);
      }
    }

    public string AcmeInfo => Acme?.ShortText ?? "";
    public string AcmeToolTip => Acme?.ToolTipText;

    public string DnssecInfo => Dnssec?.ShortText ?? "";
    public string DnssecToolTip => Dnssec?.ToolTipText;
    public string DnsV4Info => DnsV4?.ShortText ?? "";
    public string DnsV4ToolTip => DnsV4?.ToolTipText;
    public string DnsV6Info => DnsV6?.ShortText ?? "";
    public string DnsV6ToolTip => DnsV6?.ToolTipText;

    public void SetDnsSkipped(string reason)
    {
      DnsV4 = DnsCheckResult.Skipped(AddressFamily.InterNetwork, reason);
      DnsV6 = DnsCheckResult.Skipped(AddressFamily.InterNetworkV6, reason);
      Dnssec = DnssecCheckResult.Skipped(reason);
      Acme = AcmeCnameCheckResult.Skipped(reason);
    }

    public void SetDnsChecking()
    {
      DnsV4 = DnsCheckResult.Checking(AddressFamily.InterNetwork);
      DnsV6 = DnsCheckResult.Checking(AddressFamily.InterNetworkV6);
      Dnssec = DnssecCheckResult.Checking();
      Acme = AcmeCnameCheckResult.Checking();
    }

    /// <summary>
    /// Checks this website in the given session and stores the verdicts (on the ui thread).
    /// Cancellation clears the cells, any other failure is shown as an error verdict.
    /// </summary>
    public async Task RunDnsCheck(DnsCheckSession session, CancellationToken ct)
    {
      try
      {
        var (v4, v6, dnssec, acme) = await session.CheckAsync(Entity, ct);
        OnUIThread(() =>
        {
          DnsV4 = v4;
          DnsV6 = v6;
          Dnssec = dnssec;
          Acme = acme;
        });
      }
      catch (OperationCanceledException)
      {
        OnUIThread(() =>
        {
          DnsV4 = null;
          DnsV6 = null;
          Dnssec = null;
          Acme = null;
        });
      }
      catch (Exception exception)
      {
        OnUIThread(() =>
        {
          DnsV4 = DnsCheckResult.Failed(AddressFamily.InterNetwork, exception.Message);
          DnsV6 = DnsCheckResult.Failed(AddressFamily.InterNetworkV6, exception.Message);
          Dnssec = DnssecCheckResult.Failed(exception.Message);
          Acme = AcmeCnameCheckResult.Failed(exception.Message);
        });
      }
    }

    // dns check from the editor: checks the hostname and scope as currently entered, so a
    // change can be verified before saving
    private CancellationTokenSource _dnsCts;

    private bool _isCheckingDns;
    public bool IsCheckingDns
    {
      get { return _isCheckingDns; }
      private set
      {
        if (Equals(value, _isCheckingDns)) return;
        _isCheckingDns = value;
        NotifyOfPropertyChange();
        NotifyOfPropertyChange(() => CanCheckDns);
      }
    }

    public async void CheckDns()
    {
      _dnsCts?.Cancel();
      var cts = _dnsCts = new CancellationTokenSource();
      var ct = cts.Token;
      IsCheckingDns = true;
      try
      {
        var skipReason = DnsCheckSession.SkipReason(Entity);
        if (skipReason != null)
        {
          SetDnsSkipped(skipReason);
          return;
        }
        SetDnsChecking();
        var session = await DnsCheckSession.CreateAsync(Client, ct);
        await RunDnsCheck(session, ct);
      }
      catch (OperationCanceledException)
      {
        // cancelled by a new run
      }
      catch (Exception exception)
      {
        App.ShowException("DNS check failed", exception);
      }
      finally
      {
        if (ReferenceEquals(_dnsCts, cts))
        {
          _dnsCts = null;
          IsCheckingDns = false;
        }
        cts.Dispose();
      }
    }

    public bool CanCheckDns
    {
      get { return Client != null && !IsCheckingDns && !string.IsNullOrWhiteSpace(Entity.Hostname); }
    }

    protected override Task OnDeactivateAsync(bool close, CancellationToken cancellationToken)
    {
      if (close)
        _dnsCts?.Cancel();
      return base.OnDeactivateAsync(close, cancellationToken);
    }


    // live traffic counters of the connected server, filled by WebsitesViewModel while
    // ShowTraffic is on; null when off. Rates come from the previous snapshot.
    private WebsiteTraffic _traffic;
    private DateTime _trafficTimestamp;

    public WebsiteTraffic Traffic => _traffic;
    public double RequestsPerSecond { get; private set; }
    public double BytesInPerSecond { get; private set; }
    public double BytesOutPerSecond { get; private set; }

    public string TrafficActive => _traffic == null ? "" : _traffic.ActiveRequests.ToString();
    public string TrafficWebSockets => _traffic == null ? "" : _traffic.ActiveWebSockets.ToString();
    public string TrafficConnections => _traffic == null ? "" : _traffic.ActiveConnections.ToString();
    public string TrafficRequestsPerSecond => _traffic == null ? "" : RequestsPerSecond.ToString("0.0");
    public string TrafficInPerSecond => _traffic == null ? "" : ByteFormat.Format(BytesInPerSecond) + "/s";
    public string TrafficOutPerSecond => _traffic == null ? "" : ByteFormat.Format(BytesOutPerSecond) + "/s";

    public string TrafficToolTip => _traffic == null
      ? null
      : $"Since server start: {_traffic.TotalRequests} requests, {_traffic.TotalWebSockets} websockets, {_traffic.TotalConnections} tls connections, {ByteFormat.Format(_traffic.BytesIn)} in, {ByteFormat.Format(_traffic.BytesOut)} out";

    public void UpdateTraffic(WebsiteTraffic traffic, DateTime timestamp)
    {
      RequestsPerSecond = 0;
      BytesInPerSecond = 0;
      BytesOutPerSecond = 0;

      if (traffic != null && _traffic != null)
      {
        var seconds = (timestamp - _trafficTimestamp).TotalSeconds;
        if (seconds > 0)
        {
          // totals reset when the server restarts, never show a negative rate
          RequestsPerSecond = Math.Max(0, (traffic.TotalRequests + traffic.TotalWebSockets - _traffic.TotalRequests - _traffic.TotalWebSockets) / seconds);
          BytesInPerSecond = Math.Max(0, (traffic.BytesIn - _traffic.BytesIn) / seconds);
          BytesOutPerSecond = Math.Max(0, (traffic.BytesOut - _traffic.BytesOut) / seconds);
        }
      }

      _traffic = traffic;
      _trafficTimestamp = timestamp;

      NotifyOfPropertyChange(() => Traffic);
      NotifyOfPropertyChange(() => RequestsPerSecond);
      NotifyOfPropertyChange(() => BytesInPerSecond);
      NotifyOfPropertyChange(() => BytesOutPerSecond);
      NotifyOfPropertyChange(() => TrafficActive);
      NotifyOfPropertyChange(() => TrafficWebSockets);
      NotifyOfPropertyChange(() => TrafficConnections);
      NotifyOfPropertyChange(() => TrafficRequestsPerSecond);
      NotifyOfPropertyChange(() => TrafficInPerSecond);
      NotifyOfPropertyChange(() => TrafficOutPerSecond);
      NotifyOfPropertyChange(() => TrafficToolTip);
    }

    public string CertificateInfo
    {
      get
      {
        if (Entity.Certificates == null)
          return "- unknown -";
        var certificates = Entity.Certificates.OrderByDescending(c => c.ValidTill).ToArray();
        var certificate = certificates.FirstOrDefault(c => c.State == CertificateStates.Active);
        if (certificate == null)
          certificate = certificates.FirstOrDefault(c => c.State == CertificateStates.Requesting);
        if (certificate == null)
          certificate = certificates.FirstOrDefault(c => c.State == CertificateStates.Expired);
        if (certificate == null)
          return "- none -";
        switch (certificate.State)
        {
          case CertificateStates.Active:
            return $"{certificate.ValidTill:yyyy-MM-dd HH:mm}";

          default:
          case CertificateStates.Unknown:
          case CertificateStates.Requesting:
          case CertificateStates.Expired:
            return $"{certificate.ValidTill:yy-MM-dd} {certificate.State}";
        }
      }
    }


    /// <summary>
    /// Name of the CNAME record to add to the DNS zone of the website hostname
    /// for dns-01 validation, e.g. _acme-challenge.www.example.com
    /// </summary>
    public string DnsCnameName => DnsCheckSession.AcmeCnameName(Entity.Hostname);

    /// <summary>
    /// Target of the CNAME record: the acme challenge label computed by the
    /// server on save ({hostname-prefix}.{server AcmeChallengeZone})
    /// </summary>
    public string DnsCnameValue
    {
      get
      {
        if (string.IsNullOrWhiteSpace(Entity.AcmeChallengeLabel))
          return "- available after first save -";
        return Entity.AcmeChallengeLabel;
      }
    }

    public void CopyDnsName()
    {
      System.Windows.Clipboard.SetText(DnsCnameName);
    }

    public bool CanCopyDnsName
    {
      get { return !string.IsNullOrWhiteSpace(DnsCnameName); }
    }

    public void CopyDnsValue()
    {
      System.Windows.Clipboard.SetText(Entity.AcmeChallengeLabel);
    }

    public bool CanCopyDnsValue
    {
      get { return !string.IsNullOrWhiteSpace(Entity.AcmeChallengeLabel); }
    }


    public async void Ok()
    {
      if (!CanOk)
        return;
      await TryCloseAsync(true);
    }

    public bool CanOk
    {
      get { return true; }
    }

    public async void Cancel()
    {
      await TryCloseAsync(false);
    }

  }
}
