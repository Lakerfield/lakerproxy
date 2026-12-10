using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lakerfield;
using Lakerfield.Runtime;
using LakerProxy.Models;
using LakerProxy.ProxyApp.ApiExtensions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Entity = LakerProxy.Models.AclList;
using ApiEntity = LakerProxy.WebApi.Models.AclList;
using ApiError = LakerProxy.WebApi.Models.ApiError;

namespace LakerProxy.ProxyApp.Controllers
{
#if DEBUG
  [Asp.Versioning.ApiVersion("1")]
#endif
  [ApiController]
  [Route("api/v1/acllist")]
  public class AclListController : AWebApiControllerBase
  {
    public AclListController(AppServices services) : base(services)
    {
    }

    // GET: api/v1/acllist
    [HttpGet("", Name = RouteNames.AclListGet)]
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
        var lists = await Services.AclList().GetAll();
        var usage = await GetUsage();

        return Ok(lists
          .OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase)
          .Select(l => l.ToWeb(usage.GetValueOrDefault(l.Name))));
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    // GET: api/v1/acllist/5
    [HttpGet("{id:shortguid}", Name = RouteNames.AclListGetById)]
    [ProducesResponseType(typeof(ApiEntity), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetById(string id)
    {
      var (success, user, list, error) = await GetAclList(id, ApiUserRights.RoleFullAccess);
      if (!success)
        return error;
      try
      {
        var usage = await GetUsage();
        return Ok(list.ToWeb(usage.GetValueOrDefault(list.Name)));
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    // POST: api/v1/acllist
    [HttpPost("", Name = RouteNames.AclListPost)]
    [ProducesResponseType(typeof(ApiEntity), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Post([FromBody] ApiEntity value)
    {
      var (success, user, error) = await GetUser(ApiUserRights.RoleFullAccess);
      if (!success)
        return error;
      try
      {
        var validation = await Validate(value, null);
        if (validation != null)
          return validation;

        var list = new Entity()
        {
          Name = value.Name,
          Entries = value.Entries.ToList(),
          Comments = value.Comments ?? "",
        };

        await Services.AclList().Save(list, Context.Empty.Add(user));

        await WriteAuditLog(user, $"AclList {list.Name} ({list.Id}) created with {list.Entries.Count} entries");

        return CreatedAtRoute(RouteNames.AclListGetById, new { id = list.Id }, list.ToWeb());
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    // PUT: api/v1/acllist/5
    [HttpPut("{id:shortguid}", Name = RouteNames.AclListPutById)]
    [ProducesResponseType(typeof(ApiEntity), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Put(string id, [FromBody] ApiEntity value)
    {
      var (success, user, list, error) = await GetAclList(id, ApiUserRights.RoleFullAccess);
      if (!success)
        return error;
      try
      {
        var validation = await Validate(value, list);
        if (validation != null)
          return validation;

        // websites and servers reference the list by name, so a rename would silently detach them
        var usage = await GetUsage();
        var usedBy = usage.GetValueOrDefault(list.Name) ?? new List<string>();
        if (!string.Equals(AclLabel.NormalizeName(value.Name), list.Name, StringComparison.Ordinal) && usedBy.Count > 0)
          return GenerateErrorBadRequest("name", $"AclList '{list.Name}' is in use in {usedBy.Count} place(s) and cannot be renamed: {string.Join(", ", usedBy)}");

        list.Name = value.Name;
        list.Entries = value.Entries.ToList();
        list.Comments = value.Comments ?? "";

        await Services.AclList().Save(list, Context.Empty.Add(user));

        await WriteAuditLog(user, $"AclList {list.Name} ({list.Id}) updated with {list.Entries.Count} entries");

        return Ok(list.ToWeb(usedBy));
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    // DELETE: api/v1/acllist/5
    [HttpDelete("{id:shortguid}", Name = RouteNames.AclListDelete)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Delete(string id)
    {
      var (success, user, list, error) = await GetAclList(id, ApiUserRights.RoleFullAccess);
      if (!success)
        return error;
      try
      {
        // deleting a list in use would shrink an allow filter to nothing (or open a block filter)
        var usage = await GetUsage();
        var usedBy = usage.GetValueOrDefault(list.Name);
        if (usedBy != null && usedBy.Count > 0)
          return GenerateErrorBadRequest("name", $"AclList '{list.Name}' is in use in {usedBy.Count} place(s) and cannot be deleted: {string.Join(", ", usedBy)}");

        await Services.AclList().Delete(list, Context.Empty.Add(user));

        await WriteAuditLog(user, $"AclList {list.Name} ({list.Id}) deleted");

        return NoContent();
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    /// <summary>
    /// Name must be a single word and unique, every entry an ip address or cidr range
    /// </summary>
    private async Task<IActionResult> Validate(ApiEntity value, Entity current)
    {
      var name = AclLabel.NormalizeName(value?.Name);
      if (!AclLabel.IsValidName(name))
        return GenerateErrorBadRequest("name", "Name must be a single word: letters, digits, '-' and '_'");

      var existing = await Services.AclList().Find(name);
      if (existing != null && (current == null || existing.Id != current.Id))
        return GenerateErrorBadRequest("name", $"AclList '{name}' already exists");

      // "# comment" after an entry (or a comment-only line) is kept as text and ignored here
      foreach (var entry in value.Entries.Select(AclEntry.StripComment).Where(e => e.Length > 0))
      {
        if (AclLabel.TryParse(entry, out _))
          return GenerateErrorBadRequest("entries", $"'{entry}' is not allowed: an acl list cannot reference another list");
        if (!Yarp.AclNetwork.TryParse(entry, out _))
          return GenerateErrorBadRequest("entries", $"Cannot parse '{entry}' as ip address or cidr range");
      }

      return null;
    }

    /// <summary>
    /// List name to the hostnames of the websites referencing it, and "server name" for a
    /// server that has it in its allow list
    /// </summary>
    private async Task<Dictionary<string, List<string>>> GetUsage()
    {
      var usage = new Dictionary<string, List<string>>(StringComparer.Ordinal);
      foreach (var website in await Services.Website().GetAllWithoutCertificateData())
      {
        foreach (var entry in website.FilterAcl)
        {
          if (!AclLabel.TryParse(entry, out var name))
            continue;
          if (!usage.TryGetValue(name, out var hostnames))
            usage[name] = hostnames = new List<string>();
          if (!hostnames.Contains(website.Hostname))
            hostnames.Add(website.Hostname);
        }
      }
      foreach (var server in await Services.Server().GetAll())
      {
        foreach (var entry in server.AllowAcl)
        {
          if (!AclLabel.TryParse(AclEntry.StripComment(entry), out var name))
            continue;
          if (!usage.TryGetValue(name, out var users))
            usage[name] = users = new List<string>();
          var text = $"server {server.Name}";
          if (!users.Contains(text))
            users.Add(text);
        }
      }
      return usage;
    }

    private async Task<(bool success, ApiUser user, Entity list, IActionResult failedResult)> GetAclList(string idRaw, ApiUserRights requiredRights)
    {
      var (success, user, error) = await GetUser(requiredRights);
      if (!success)
        return (false, user, null, error);

      Entity list = default;
      if (ShortGuid.TryParse(idRaw, out var id))
        list = await Services.AclList().GetById(id);

      if (list == null)
        error = GenerateErrorNotFound("acllist", "AclList not found");

      return (error == null, user, list, error);
    }
  }
}
