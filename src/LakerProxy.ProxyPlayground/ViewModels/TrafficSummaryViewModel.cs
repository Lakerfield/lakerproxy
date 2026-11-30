using System;
using System.Linq;
using Caliburn.Micro;
using LakerProxy.ProxyPlayground.Tools;
using LakerProxy.WebApi.Models;

namespace LakerProxy.ProxyPlayground.ViewModels
{
  /// <summary>
  /// Server wide totals for the traffic footer of the websites tab, one property per field
  /// so the footer keeps a fixed layout while the numbers change every second
  /// </summary>
  public class TrafficSummaryViewModel : PropertyChangedBase
  {
    private string _active = "";
    private string _webSockets = "";
    private string _connections = "";
    private string _requestsPerSecond = "";
    private string _in = "";
    private string _out = "";
    private string _unknownActive = "";
    private string _unknownRequestsPerSecond = "";
    private string _unknownTotal = "";
    private string _since = "";
    private string _error = "";

    public string Active { get => _active; private set { _active = value; NotifyOfPropertyChange(); } }
    public string WebSockets { get => _webSockets; private set { _webSockets = value; NotifyOfPropertyChange(); } }
    public string Connections { get => _connections; private set { _connections = value; NotifyOfPropertyChange(); } }
    public string RequestsPerSecond { get => _requestsPerSecond; private set { _requestsPerSecond = value; NotifyOfPropertyChange(); } }
    public string In { get => _in; private set { _in = value; NotifyOfPropertyChange(); } }
    public string Out { get => _out; private set { _out = value; NotifyOfPropertyChange(); } }
    public string UnknownActive { get => _unknownActive; private set { _unknownActive = value; NotifyOfPropertyChange(); } }
    public string UnknownRequestsPerSecond { get => _unknownRequestsPerSecond; private set { _unknownRequestsPerSecond = value; NotifyOfPropertyChange(); } }
    public string UnknownTotal { get => _unknownTotal; private set { _unknownTotal = value; NotifyOfPropertyChange(); } }
    public string Since { get => _since; private set { _since = value; NotifyOfPropertyChange(); } }
    public string Error { get => _error; private set { _error = value; NotifyOfPropertyChange(); } }

    public void Update(ServerTraffic traffic, ServerTraffic previous)
    {
      long Sum(ServerTraffic t, Func<WebsiteTraffic, long> value) => t.Websites.Sum(value) + value(t.Unknown);

      var seconds = previous == null ? 0 : (traffic.Timestamp - previous.Timestamp).TotalSeconds;
      double Rate(Func<WebsiteTraffic, long> value) => seconds <= 0 ? 0 : Math.Max(0, (Sum(traffic, value) - Sum(previous, value)) / seconds);

      var unknown = traffic.Unknown;
      var unknownPerSecond = seconds <= 0 ? 0 : Math.Max(0, (unknown.TotalRequests - previous.Unknown.TotalRequests) / seconds);

      Active = Sum(traffic, t => t.ActiveRequests).ToString();
      WebSockets = Sum(traffic, t => t.ActiveWebSockets).ToString();
      Connections = Sum(traffic, t => t.ActiveConnections).ToString();
      RequestsPerSecond = Rate(t => t.TotalRequests + t.TotalWebSockets).ToString("0.0");
      In = ByteFormat.Format(Rate(t => t.BytesIn)) + "/s";
      Out = ByteFormat.Format(Rate(t => t.BytesOut)) + "/s";
      UnknownActive = unknown.ActiveRequests.ToString();
      UnknownRequestsPerSecond = unknownPerSecond.ToString("0.0");
      UnknownTotal = unknown.TotalRequests.ToString();
      Since = traffic.StartedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
      Error = "";
    }

    public void SetError(string message)
    {
      Error = message ?? "";
    }

    public void Clear()
    {
      Active = WebSockets = Connections = RequestsPerSecond = In = Out = "";
      UnknownActive = UnknownRequestsPerSecond = UnknownTotal = Since = Error = "";
    }
  }
}
