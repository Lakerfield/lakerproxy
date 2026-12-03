using System;
using System.Linq;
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
      return new WebsiteViewModel(Entity.Clone());

    }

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
    /// Grid column: the filter kind followed by the number of resolved acl entries, e.g. "Allow acl (3)"
    /// </summary>
    public string FilterInfo
    {
      get
      {
        var text = Converters.HumanizeConverter.Humanize(Entity.Filter.ToString());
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

    public string DnssecInfo => Dnssec?.ShortText ?? "";
    public string DnssecToolTip => Dnssec?.ToolTipText;
    public string DnsV4Info => DnsV4?.ShortText ?? "";
    public string DnsV4ToolTip => DnsV4?.ToolTipText;
    public string DnsV6Info => DnsV6?.ShortText ?? "";
    public string DnsV6ToolTip => DnsV6?.ToolTipText;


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
    public string DnsCnameName
    {
      get
      {
        var hostname = (Entity.Hostname ?? "").Trim().TrimEnd('.');
        if (hostname.StartsWith("*."))
          hostname = hostname.Substring(2);
        if (hostname.Length == 0)
          return "";
        return $"_acme-challenge.{hostname}";
      }
    }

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
