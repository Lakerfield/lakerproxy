using Lakerfield.Runtime;
using LakerProxy.Storage.Collections;

namespace LakerProxy
{
  public static class ServicesExtensions
  {

    public static AclListCollection AclList(this AppServices services)
    {
      return services.Get<AclListCollection>();
    }

    public static AcmeAccountCollection AcmeAccount(this AppServices services)
    {
      return services.Get<AcmeAccountCollection>();
    }

    public static AcmeLogCollection AcmeLog(this AppServices services)
    {
      return services.Get<AcmeLogCollection>();
    }

    public static ApiUserCollection ApiUser(this AppServices services)
    {
      return services.Get<ApiUserCollection>();
    }

    public static IpBlockCollection IpBlock(this AppServices services)
    {
      return services.Get<IpBlockCollection>();
    }

    public static LogCollection Log(this AppServices services)
    {
      return services.Get<LogCollection>();
    }

    public static ScanRuleCollection ScanRule(this AppServices services)
    {
      return services.Get<ScanRuleCollection>();
    }

    public static ScanSettingsCollection ScanSettings(this AppServices services)
    {
      return services.Get<ScanSettingsCollection>();
    }

    public static ServerCollection Server(this AppServices services)
    {
      return services.Get<ServerCollection>();
    }

    public static WebsiteCollection Website(this AppServices services)
    {
      return services.Get<WebsiteCollection>();
    }

    public static WebsiteDataCollection WebsiteData(this AppServices services)
    {
      return services.Get<WebsiteDataCollection>();
    }

  }
}
