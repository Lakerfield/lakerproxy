using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lakerfield;
using Lakerfield.Runtime;
using LakerProxy.Models;
using LakerProxy.ProxyApp.ApiExtensions;
using LakerProxy.ProxyApp.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Entity = LakerProxy.Models.ScanRule;
using ApiEntity = LakerProxy.WebApi.Models.ScanRule;
using ApiSettings = LakerProxy.WebApi.Models.ScanSettings;
using ApiError = LakerProxy.WebApi.Models.ApiError;

namespace LakerProxy.ProxyApp.Controllers
{
#if DEBUG
  [Asp.Versioning.ApiVersion("1")]
#endif
  [ApiController]
  [Route("api/v1/scanrule")]
  public class ScanRuleController : AWebApiControllerBase
  {
    public ScanRuleController(AppServices services) : base(services)
    {
    }

    // GET: api/v1/scanrule
    [HttpGet("", Name = RouteNames.ScanRuleGet)]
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
        var rules = await Services.ScanRule().GetAll();
        var usage = await GetUsage();

        return Ok(rules
          .OrderBy(r => r.Code, StringComparer.OrdinalIgnoreCase)
          .Select(r => r.ToWeb(usage.GetValueOrDefault(r.Id))));
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    // GET: api/v1/scanrule/5
    [HttpGet("{id:shortguid}", Name = RouteNames.ScanRuleGetById)]
    [ProducesResponseType(typeof(ApiEntity), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetById(string id)
    {
      var (success, user, rule, error) = await GetScanRule(id, ApiUserRights.RoleFullAccess);
      if (!success)
        return error;
      try
      {
        var usage = await GetUsage();
        return Ok(rule.ToWeb(usage.GetValueOrDefault(rule.Id)));
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    // POST: api/v1/scanrule
    [HttpPost("", Name = RouteNames.ScanRulePost)]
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

        var rule = new Entity();
        Apply(value, rule);

        await Services.ScanRule().Save(rule, Context.Empty.Add(user));

        await WriteAuditLog(user, $"ScanRule {rule.Code} ({rule.Id}) created");

        return CreatedAtRoute(RouteNames.ScanRuleGetById, new { id = rule.Id }, rule.ToWeb());
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    // PUT: api/v1/scanrule/5
    [HttpPut("{id:shortguid}", Name = RouteNames.ScanRulePutById)]
    [ProducesResponseType(typeof(ApiEntity), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Put(string id, [FromBody] ApiEntity value)
    {
      var (success, user, rule, error) = await GetScanRule(id, ApiUserRights.RoleFullAccess);
      if (!success)
        return error;
      try
      {
        var validation = await Validate(value, rule);
        if (validation != null)
          return validation;

        // websites keep the id of the rule, so a new code follows on its own
        Apply(value, rule);

        await Services.ScanRule().Save(rule, Context.Empty.Add(user));

        await WriteAuditLog(user, $"ScanRule {rule.Code} ({rule.Id}) updated");

        var usage = await GetUsage();
        return Ok(rule.ToWeb(usage.GetValueOrDefault(rule.Id)));
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    // DELETE: api/v1/scanrule/5
    /// <summary>
    /// A website that opted out of the rule simply no longer does: nothing is left to skip.
    /// </summary>
    [HttpDelete("{id:shortguid}", Name = RouteNames.ScanRuleDelete)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Delete(string id)
    {
      var (success, user, rule, error) = await GetScanRule(id, ApiUserRights.RoleFullAccess);
      if (!success)
        return error;
      try
      {
        await Services.ScanRule().Delete(rule, Context.Empty.Add(user));

        await WriteAuditLog(user, $"ScanRule {rule.Code} ({rule.Id}) deleted");

        return NoContent();
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    // GET: api/v1/scanrule/settings
    /// <summary>
    /// When a scanning address is blocked: the same on all servers that share the database.
    /// </summary>
    [HttpGet("settings", Name = RouteNames.ScanSettingsGet)]
    [ProducesResponseType(typeof(ApiSettings), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetSettings()
    {
      var (success, user, error) = await GetUser(ApiUserRights.RoleFullAccess);
      if (!success)
        return error;
      try
      {
        var settings = await Services.ScanSettings().Get() ?? new ScanSettings();
        return Ok(ToWeb(settings));
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    // PUT: api/v1/scanrule/settings
    [HttpPut("settings", Name = RouteNames.ScanSettingsPut)]
    [ProducesResponseType(typeof(ApiSettings), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiError), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> PutSettings([FromBody] ApiSettings value)
    {
      var (success, user, error) = await GetUser(ApiUserRights.RoleFullAccess);
      if (!success)
        return error;
      try
      {
        if (value == null)
          return GenerateErrorBadRequest("settings", "No settings given");
        if (value.Threshold < 1)
          return GenerateErrorBadRequest("threshold", "The threshold must be 1 or more");
        if (value.WindowSeconds < 1 || value.WindowSeconds > 86400)
          return GenerateErrorBadRequest("windowSeconds", "The window must be between 1 second and 1 day (86400 seconds)");
        if (value.BlockMinutes < 1)
          return GenerateErrorBadRequest("blockMinutes", "The block must last 1 minute or more");

        var settings = await Services.ScanSettings().Get() ?? new ScanSettings();
        settings.Threshold = value.Threshold;
        settings.WindowSeconds = value.WindowSeconds;
        settings.BlockMinutes = value.BlockMinutes;

        await Services.ScanSettings().Save(settings, Context.Empty.Add(user));

        await WriteAuditLog(user, $"ScanSettings updated: score {settings.Threshold} within {settings.WindowSeconds} s blocks for {settings.BlockMinutes} min");

        return Ok(ToWeb(settings));
      }
      catch (Exception e)
      {
        return e.ToActionResult();
      }
    }

    private static ApiSettings ToWeb(ScanSettings settings)
    {
      return new ApiSettings()
      {
        Threshold = settings.Threshold,
        WindowSeconds = settings.WindowSeconds,
        BlockMinutes = settings.BlockMinutes,
      };
    }

    private static void Apply(ApiEntity value, Entity rule)
    {
      rule.Code = value.Code;
      rule.Name = (value.Name ?? "").Trim();
      rule.Enabled = value.Enabled;
      rule.Patterns = ScanRuleSet.CleanPatterns(value.Patterns);
      rule.Regex = (value.Regex ?? "").Trim();
      rule.Score = value.Score;
      rule.BlockPermanently = value.BlockPermanently;
      rule.Comments = value.Comments ?? "";
    }

    /// <summary>
    /// Code must be a single word and unique; the rule needs a pattern or a usable regex
    /// </summary>
    private async Task<IActionResult> Validate(ApiEntity value, Entity current)
    {
      var code = AclLabel.NormalizeName(value?.Code);
      if (!AclLabel.IsValidName(code))
        return GenerateErrorBadRequest("code", "Code must be a single word: letters, digits, '-' and '_'");

      var existing = await Services.ScanRule().Find(code);
      if (existing != null && (current == null || existing.Id != current.Id))
        return GenerateErrorBadRequest("code", $"ScanRule '{code}' already exists");

      if (value.Score < 0)
        return GenerateErrorBadRequest("score", "The score cannot be negative");

      var problem = ScanRuleSet.Validate(value.Patterns, value.Regex);
      if (problem != null)
        return GenerateErrorBadRequest(string.IsNullOrWhiteSpace(value.Regex) ? "patterns" : "regex", problem);

      return null;
    }

    /// <summary>
    /// Rule id to the hostnames of the websites that opted out of it
    /// </summary>
    private async Task<Dictionary<ShortGuid, List<string>>> GetUsage()
    {
      var usage = new Dictionary<ShortGuid, List<string>>();
      foreach (var website in await Services.Website().GetAllWithoutCertificateData())
      {
        foreach (var id in website.ScanRulesSkipped)
        {
          if (!usage.TryGetValue(id, out var hostnames))
            usage[id] = hostnames = new List<string>();
          if (!hostnames.Contains(website.Hostname))
            hostnames.Add(website.Hostname);
        }
      }
      return usage;
    }

    private async Task<(bool success, ApiUser user, Entity rule, IActionResult failedResult)> GetScanRule(string idRaw, ApiUserRights requiredRights)
    {
      var (success, user, error) = await GetUser(requiredRights);
      if (!success)
        return (false, user, null, error);

      Entity rule = default;
      if (ShortGuid.TryParse(idRaw, out var id))
        rule = await Services.ScanRule().GetById(id);

      if (rule == null)
        error = GenerateErrorNotFound("scanrule", "ScanRule not found");

      return (error == null, user, rule, error);
    }
  }
}
