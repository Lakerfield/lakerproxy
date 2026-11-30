using System;
using System.Linq;
using System.Threading.Tasks;
using Lakerfield.Runtime;
using LakerProxy.ProxyApp.ApiExtensions;
using LakerProxy.ProxyApp.Yarp;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using ApiEntity = LakerProxy.WebApi.Models.ServerTraffic;
using ApiWebsiteEntity = LakerProxy.WebApi.Models.WebsiteTraffic;
using ApiError = LakerProxy.WebApi.Models.ApiError;

namespace LakerProxy.ProxyApp.Controllers
{
#if DEBUG
  [Asp.Versioning.ApiVersion("1")]
#endif
  [ApiController]
  [Route("api/v1/traffic")]
  public class TrafficController : AWebApiControllerBase
  {
    private readonly TrafficStats _traffic;

    public TrafficController(AppServices services, TrafficStats traffic) : base(services)
    {
      _traffic = traffic;
    }


    // GET: api/v1/traffic
    [HttpGet("", Name = RouteNames.TrafficGet)]
    [ProducesResponseType(typeof(ApiEntity), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Get()
    {
      var (success, user, error) = await GetUser(ApiUserRights.RoleFullAccess);
      if (!success)
        return error;
      try
      {
        var result = new ApiEntity()
        {
          Timestamp = DateTime.UtcNow,
          StartedAt = _traffic.StartedAt,
          Unknown = ToWeb("", _traffic.Unknown),
          Websites = _traffic.Websites
            .Select(kv => ToWeb(kv.Key, kv.Value))
            .ToList(),
        };
        return Ok(result);
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    private static ApiWebsiteEntity ToWeb(string websiteId, TrafficCounters counters)
    {
      return new ApiWebsiteEntity()
      {
        WebsiteId = websiteId,
        ActiveRequests = counters.ActiveRequests,
        TotalRequests = counters.TotalRequests,
        ActiveWebSockets = counters.ActiveWebSockets,
        TotalWebSockets = counters.TotalWebSockets,
        ActiveConnections = counters.ActiveConnections,
        TotalConnections = counters.TotalConnections,
        BytesIn = counters.BytesIn,
        BytesOut = counters.BytesOut,
      };
    }

  }
}
