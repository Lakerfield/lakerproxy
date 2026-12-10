using System.Collections.Generic;
using System.Threading.Tasks;
using Lakerfield;
using Lakerfield.Storage;
using LakerProxy.Models;

namespace LakerProxy.Service
{

  public interface ILogCollection : IBaseCollection<Log>
  {
    Log New(string? message = default);
    Task Insert(Log entity, IAppTransaction? transaction = default);
    IDataObservable<Log> Observe(Log.Filter filter);
    Task<IEnumerable<Log>> FindBy(Log.Filter filter);
  }

  public interface IApiUserCollection : IBaseObservableCollection<ApiUser>, ISaveToCollection<ApiUser>, IDeleteFromCollection<ApiUser>
  {
    Task<ApiUser?> Login(string apiKey);
  }

  public interface IServerCollection : IBaseObservableCollection<Server>, ISaveToCollection<Server>
  {
    Task<Server> Find(string name);
    Task<Server> FindOrCreate(string name, ServerServices services = ServerServices.None);
  }

  public interface IWebsiteCollection : IBaseObservableCollection<Website>, ISaveToCollection<Website>, IDeleteFromCollection<Website>
  {
    Task<Website?> FindByHostname(string name);

    /// <summary>
    /// All websites with the certificate pfx/pem/key fields left out (dates and state
    /// are kept). For listings that never need the actual certificates.
    /// </summary>
    Task<List<Website>> GetAllWithoutCertificateData();
  }

  public interface IAcmeAccountCollection : IBaseObservableCollection<AcmeAccount>, ISaveToCollection<AcmeAccount>
  {
    Task<AcmeAccount?> FindDefault();
  }

  public interface IAclListCollection : IBaseObservableCollection<AclList>, ISaveToCollection<AclList>, IDeleteFromCollection<AclList>
  {
    Task<AclList?> Find(string name);
  }

  public interface IIpBlockCollection : IBaseObservableCollection<IpBlock>
  {
    /// <summary>
    /// Stores the block, or moves the end of the block on this address: never earlier. With
    /// keepDescription a block that exists keeps its source and reason.
    /// </summary>
    Task Block(string address, System.DateTime expiresAtUtc, string source, string reason, bool keepDescription, string server);
    Task Unblock(string address);
  }

  public interface IScanRuleCollection : IBaseObservableCollection<ScanRule>, ISaveToCollection<ScanRule>, IDeleteFromCollection<ScanRule>
  {
    Task<ScanRule?> Find(string code);
  }

  public interface IScanSettingsCollection : IBaseObservableCollection<ScanSettings>, ISaveToCollection<ScanSettings>
  {
    /// <summary>
    /// The one settings document; null when it was never saved
    /// </summary>
    Task<ScanSettings?> Get();
  }

  public interface IWebsiteDataCollection : IBaseCollection<WebsiteData>, ISaveToCollection<WebsiteData>
  {
    Task<WebsiteData?> GetLatest();
    Task DeleteOldest();
  }



  public interface IRawCollection
  {
    Task<string> DbStats();
    Task<string> HostInfo();
    Task<string> MonitoringStatus();
    Task<string> Top();
    Task<string> Ping();
  }

}
