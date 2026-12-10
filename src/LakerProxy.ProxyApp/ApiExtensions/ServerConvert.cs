using System.Threading.Tasks;
using Lakerfield.Runtime;
using Entity = LakerProxy.Models.Server;
using WebEntity = LakerProxy.WebApi.Models.Server;

namespace LakerProxy.ProxyApp.ApiExtensions
{
  public static class ServerConvert
  {

    public static async Task<WebEntity> ToWeb(this Entity entity, AppServices services, ApiLookups lookups = null)
    {
      if (entity == null)
        return null;

      lookups ??= new ApiLookups(services);

      var result = new WebEntity()
      {
        Id = entity.Id,
        Name = entity.Name ?? "",
        Hostname = entity.Hostname ?? "",
        AcmeChallengeZone = entity.AcmeChallengeZone ?? "",
        Services = (LakerProxy.WebApi.ServerServices)entity.Services,
        CertificateRenewalPaused = entity.CertificateRenewalPaused,
        Comments = entity.Comments ?? "",
        AllowAcl = entity.AllowAcl,
      };

      result.AcmeAccount = await lookups.AcmeAccountCode(entity.AcmeAccount);

      return result;
    }

  }
}
