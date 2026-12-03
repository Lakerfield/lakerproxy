extern alias IPNetwork2;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lakerfield;
using Lakerfield.Runtime;
using LakerProxy.ProxyApp.ApiExtensions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Entity = LakerProxy.Models.Website;
using ApiEntity = LakerProxy.WebApi.Models.Website;
using ApiError = LakerProxy.WebApi.Models.ApiError;

namespace LakerProxy.ProxyApp.Controllers
{
  //[Authorize]
#if DEBUG
  [Asp.Versioning.ApiVersion("1")]
#endif
  [ApiController]
  [Route("api/v1/website")]
  public class WebsiteController : AWebApiControllerBase
  {
    public WebsiteController(AppServices services) : base(services)
    {
    }


    // GET: api/website
    [HttpGet("", Name = RouteNames.WebsiteGet)]
    [ProducesResponseType(typeof(IEnumerable<ApiEntity>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Get()
    {
      var (success, user, error) = await GetUser(ApiUserRights.RoleFullAccess);
      if (!success)
        return error;
      try
      {
        // the list never exposes certificate data, so leave the pfx/pem blobs in the database
        var websites = await Services.Website().GetAllWithoutCertificateData();

        var lookups = new ApiLookups(Services);
        return Ok(websites.SelectAsync(e => e.ToWeb(Services, lookups)));
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    // GET: api/website/5
    [HttpGet("{id:shortguid}", Name = RouteNames.WebsiteGetById)]
    [ProducesResponseType(typeof(ApiEntity), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetById(string id)
    {
      var (success, user, website, error) = await GetWebsite(id, ApiUserRights.RoleFullAccess);
      if (!success)
        return error;
      try
      { 
        return Ok(await website.ToWeb(Services));
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    // POST: api/website
    [HttpPost("", Name = RouteNames.WebsitePost)]
    [ProducesResponseType(typeof(ApiEntity), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    //[ProducesResponseType(typeof(ApiError), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Post([FromBody] ApiEntity value)
    {
      var (success, user, error) = await GetUser(ApiUserRights.RoleFullAccess);
      if (!success)
        return error;
      try
      {
        var website = new Entity()
        {
          Hostname = value.Hostname,
          ForceRenew = value.ForceRenew,
          Scope = (CertificateScope)value.Scope,
          Kind = (WebsiteKind)value.Kind,
          Destination = value.Destination,
          DestinationProtocol = (DestinationProtocol)value.DestinationProtocol,
          DestinationAcceptAnyCertificate = value.DestinationAcceptAnyCertificate,
          Servers = await ConvertServerNamesToIds(value.Servers),
          Filter = (FilterKind)value.Filter,
          FilterAcl = await TestFilterAcl(value.FilterAcl),
          FilterDestination = value.FilterDestination,
          MaxRequestBodySize = WebsiteConvert.ConvertToMaxRequestBodySize(value.MaxRequestBodySize),
          MaxWebsiteDataSize = WebsiteConvert.ConvertToMaxWebsiteDataSize(value.MaxWebsiteDataSize),
          Comments = value.Comments,
          Tags = ApiEntity.NormalizeTags(value.Tags),
          //CreatedBy =
          //CreatedAt = 
        };

        // a new website without servers belongs to the server that received the request
        if (website.Servers.Count == 0)
          website.Servers.Add(Program.Server.Id);

        website.AcmeAccount = await ConvertAcmeAccountCodeToId(value.AcmeAccount);
        await ApplyDefaultAcmeAccount(website);

        await Services.Website().Save(website, Context.Empty);

        await WriteAuditLog(user, $"Website {website.Hostname} ({website.Id}) created");

        return CreatedAtRoute(RouteNames.WebsiteGetById, new { id = website.Id }, await website.ToWeb(Services));
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    /// <summary>
    /// A website without an acme account uses the account of its primary (first) server.
    /// </summary>
    private async Task ApplyDefaultAcmeAccount(Entity website)
    {
      if (!ShortGuid.IsEmpty(website.AcmeAccount))
        return;

      var primaryServerId = website.Servers.FirstOrDefault();
      if (ShortGuid.IsEmpty(primaryServerId))
        return;

      var server = await Services.Server().GetById(primaryServerId);
      if (server != null && !ShortGuid.IsEmpty(server.AcmeAccount))
        website.AcmeAccount = server.AcmeAccount;
    }

    /// <summary>
    /// Every entry is an ip address, a cidr range or "@name" of an existing acl list, optionally
    /// followed by "# comment". Lines are stored as typed (comments included), blank lines dropped.
    /// </summary>
    private async Task<List<string>> TestFilterAcl(IEnumerable<string> acls)
    {
      var result = new List<string>();
      foreach (var line in acls.Select(a => (a ?? "").Trim()).Where(a => a.Length > 0))
      {
        var acl = AclEntry.StripComment(line);
        if (acl.Length == 0)
        {
          // comment-only line, kept for the reader
          result.Add(line);
          continue;
        }

        if (AclLabel.TryParse(acl, out var name))
        {
          if (await Services.AclList().Find(name) == null)
            throw new OperationAbortedException($"Unknown acl list '{AclLabel.Format(name)}' in FilterAcl");
          result.Add(line);
          continue;
        }

        if (!IPNetwork2::System.Net.IPNetwork2.TryParse(acl, out var network))
          throw new OperationAbortedException($"Cannot parse FilterAcl {acl}");
        result.Add(line);
      }
      return result;
    }

    // POST: api/website/5/websitedata
    [HttpPost("{id:shortguid}/websitedata", Name = RouteNames.WebsiteUploadWebsiteData)]
    [ProducesResponseType(typeof(ApiEntity), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> UploadWebsiteData(string id, IFormFile file)
    {
      var (success, user, website, error) = await GetWebsite(id, ApiUserRights.RoleFullAccess);
      if (!success)
        return error;
      try
      {
        if (file == null || file.Length == 0)
          return GenerateErrorNotFound("file", "Missing form file 'file'");

        await Yarp.WebsiteDataUpload.Save(Services, user, website, file);

        await WriteAuditLog(user, $"Website zip '{file.FileName}' ({file.Length} bytes) uploaded to {website.Hostname} via management api");

        return Ok(await website.ToWeb(Services));
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    // GET: api/website/5/websitedata
    [HttpGet("{id:shortguid}/websitedata", Name = RouteNames.WebsiteDownloadWebsiteData)]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> DownloadWebsiteData(string id)
    {
      var (success, user, website, error) = await GetWebsite(id, ApiUserRights.RoleFullAccess);
      if (!success)
        return error;
      try
      {
        if (ShortGuid.IsEmpty(website.WebsiteData))
          return GenerateErrorNotFound("websitedata", "Website has no uploaded zip");

        var data = await Services.WebsiteData().GetById(website.WebsiteData);
        if (data?.Data == null || data.Data.Length == 0)
          return GenerateErrorNotFound("websitedata", "Website zip not found");

        var fileName = string.IsNullOrWhiteSpace(data.Version) ? $"{website.Hostname}.zip" : data.Version;
        return File(data.Data, "application/zip", fileName);
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    // DELETE: api/website/5/websitedata
    [HttpDelete("{id:shortguid}/websitedata", Name = RouteNames.WebsiteDeleteWebsiteData)]
    [ProducesResponseType(typeof(ApiEntity), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> DeleteWebsiteData(string id)
    {
      var (success, user, website, error) = await GetWebsite(id, ApiUserRights.RoleFullAccess);
      if (!success)
        return error;
      try
      {
        await Yarp.WebsiteDataUpload.Delete(Services, user, website);

        await WriteAuditLog(user, $"Website zip removed from {website.Hostname}");

        return Ok(await website.ToWeb(Services));
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    // PUT: api/website/5
    [HttpPut("{id}", Name = RouteNames.WebsitePutById)]
    [ProducesResponseType(typeof(ApiEntity), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Put(string id, [FromBody] ApiEntity value)
    {
      var (success, user, website, error) = await GetWebsite(id, ApiUserRights.RoleFullAccess);
      if (!success)
        return error;
      try
      {
        var dbContext = Context.Empty;

        website.Hostname = value.Hostname;
        website.ForceRenew = value.ForceRenew;
        website.Scope = (CertificateScope)value.Scope;
        website.Kind = (WebsiteKind) value.Kind;
        website.Destination = value.Destination;
        website.DestinationProtocol = (DestinationProtocol)value.DestinationProtocol;
        website.DestinationAcceptAnyCertificate = value.DestinationAcceptAnyCertificate;
        website.Servers = await ConvertServerNamesToIds(value.Servers);
        website.Filter = (FilterKind)value.Filter;
        website.FilterAcl = await TestFilterAcl(value.FilterAcl);
        website.FilterDestination = value.FilterDestination;
        website.AcmeAccount = await ConvertAcmeAccountCodeToId(value.AcmeAccount);
        await ApplyDefaultAcmeAccount(website);
        website.MaxRequestBodySize = WebsiteConvert.ConvertToMaxRequestBodySize(value.MaxRequestBodySize);
        website.MaxWebsiteDataSize = WebsiteConvert.ConvertToMaxWebsiteDataSize(value.MaxWebsiteDataSize);
        website.Comments = value.Comments;
        website.Tags = ApiEntity.NormalizeTags(value.Tags);

        await Services.Website().Save(website, dbContext);

        await WriteAuditLog(user, $"Website {website.Hostname} ({website.Id}) updated");

        return Ok(await website.ToWeb(Services));
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    // DELETE: api/website/5
    [HttpDelete("{id}", Name = RouteNames.WebsiteDelete)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Delete(string id)
    {
      var (success, user, website, error) = await GetWebsite(id, ApiUserRights.RoleAdministrator);
      if (!success)
        return error;
      try
      {
        if (website.Kind == WebsiteKind.Offline)
        {
          await Services.Website().Delete(website, Context.Empty).ConfigureAwait(false);

          await WriteAuditLog(user, $"Website {website.Hostname} ({website.Id}) deleted");
        }
        else
        {
          website.Kind = WebsiteKind.Offline;

          await Services.Website().Save(website, Context.Empty);

          await WriteAuditLog(user, $"Website {website.Hostname} ({website.Id}) set offline");
        }


        return NoContent();
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }



  }
}
