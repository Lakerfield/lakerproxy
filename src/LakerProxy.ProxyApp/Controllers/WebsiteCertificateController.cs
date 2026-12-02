using System;
using System.Linq;
using System.Threading.Tasks;
using Lakerfield;
using Lakerfield.Runtime;
using LakerProxy.Models;
using LakerProxy.ProxyApp.ApiExtensions;
using LakerProxy.ProxyApp.Yarp;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using ApiEntity = LakerProxy.WebApi.Models.Certificate;
using ApiError = LakerProxy.WebApi.Models.ApiError;

namespace LakerProxy.ProxyApp.Controllers
{
  //[Authorize]
#if DEBUG
  [Asp.Versioning.ApiVersion("1")]
#endif
  [ApiController]
  [Route("api/v1/websitecertificate")]
  public class WebsiteCertificateController : AWebApiControllerBase
  {
    public WebsiteCertificateController(AppServices services) : base(services)
    {
    }

    // GET: api/websitecertificate/5
    [HttpGet("{id:shortguid}", Name = RouteNames.WebsiteCertificateGetById)]
    [ProducesResponseType(typeof(ApiEntity), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetCertificateById(string id)
    {
      var (success, user, website, error) = await GetWebsite(id, ApiUserRights.RoleFullAccess);
      if (!success)
        return error;
      try
      {
        return Ok(await website.ToWebCertificate(Services));
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    // POST: api/websitecertificate/5
    /// <summary>
    /// Imports a certificate (pem chain + pem key, as exported by the GET) as the active
    /// certificate of the website, e.g. when a website is moved between proxy databases.
    /// The pfx is rebuilt from the pem data, so a pfx in the request is ignored.
    /// </summary>
    [HttpPost("{id:shortguid}", Name = RouteNames.WebsiteCertificatePost)]
    [ProducesResponseType(typeof(ApiEntity), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Post(string id, [FromBody] ApiEntity value)
    {
      var (success, user, website, error) = await GetWebsite(id, ApiUserRights.RoleFullAccess);
      if (!success)
        return error;
      try
      {
        var pemChain = value?.PemCertificate?.Trim();
        var pemKey = value?.PemCertificateKey?.Trim();
        if (string.IsNullOrWhiteSpace(pemChain) || string.IsNullOrWhiteSpace(pemKey))
          return GenerateErrorBadRequest("certificate", "PemCertificate and PemCertificateKey are required");

        // the same certificate is already active: nothing to do
        var active = website.GetActiveCertificate();
        if (active != null && active.State == CertificateStates.Active && string.Equals(active.Certificate?.Trim(), pemChain, StringComparison.Ordinal))
          return Ok(await website.ToWebCertificate(Services));

        byte[] pfx;
        DateTime validFrom, validTill;
        try
        {
          pfx = PfxBuilder.Build(pemChain, pemKey, WebsiteContextExtensions.PfxPassword, out var leaf);
          using (leaf)
          {
            validFrom = leaf.NotBefore;
            validTill = leaf.NotAfter;
          }
        }
        catch (Exception e)
        {
          return GenerateErrorBadRequest("certificate", $"Invalid certificate or key: {e.Message}");
        }

        var imported = new Website.CertificateData()
        {
          State = CertificateStates.Active,
          CertificatePfx = pfx,
          Certificate = pemChain,
          CertificateKey = pemKey,
          ValidFrom = validFrom,
          ValidTill = validTill,
        };
        website.Certificates.Add(imported);

        // keep the history short, same rule as a renewal
        if (website.Certificates.Count > 3)
        {
          var certificatesToRemove = website.Certificates
            .Where(c => c != imported)
            .OrderByDescending(c => c.ValidTill)
            .Skip(2)
            .ToArray();
          foreach (var certificateToRemove in certificatesToRemove)
            website.Certificates.Remove(certificateToRemove);
        }

        await Services.Website().Save(website, Context.Empty.Add(user));

        await WriteAuditLog(user, $"Certificate valid till {validTill:yyyy-MM-dd} imported on {website.Hostname} ({website.Id})");

        return Ok(await website.ToWebCertificate(Services));
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

  }
}
