using System.Threading.Tasks;
using Lakerfield.Runtime;
using Entity = LakerProxy.Models.ApiUser;
using WebEntity = LakerProxy.WebApi.Models.ApiUser;

namespace LakerProxy.ProxyApp.ApiExtensions
{
  public static class ApiUserConvert
  {

    public static async Task<WebEntity> ToWeb(this Entity entity, AppServices services, ApiLookups lookups = null)
    {
      if (entity == null)
        return null;

      lookups ??= new ApiLookups(services);

      var result = new WebEntity()
      {
        Id = entity.Id,
        Name = entity.Name,
        Hostname = entity.Hostname,
        ApiKey = "",
        Server = entity.PrimaryServer,
        Rights = (LakerProxy.WebApi.ApiUserRights)entity.Rights,
        Comments = entity.Comments,
      };

      var name = await lookups.ServerName(entity.PrimaryServer);
      if (!string.IsNullOrWhiteSpace(name))
        result.Server = name;

      result.Website = (await services.Website().GetById(entity.Website))?.Hostname ?? "";

      result.AcmeAccount = await lookups.AcmeAccountCode(entity.AcmeAccount);

      return result;
    }

  }
}
