using System.Collections.Generic;
using System.Threading.Tasks;
using Lakerfield;
using Lakerfield.Runtime;
using LakerProxy.Models;
using LakerProxy.ProxyApp.Yarp;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;

namespace LakerProxy.ProxyApp.Providers
{
  public class SuperAwesomeFileProvider : IFileProvider
  {
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly AppServices _services;

    private readonly Dictionary<ShortGuid, Task<SuperAwesomeWebsite>> _websites;

    public SuperAwesomeFileProvider(IHttpContextAccessor httpContextAccessor, AppServices services)
    {
      _httpContextAccessor = httpContextAccessor;
      _services = services;

      _websites = new Dictionary<ShortGuid, Task<SuperAwesomeWebsite>>();
    }

    private Task<SuperAwesomeWebsite> GetWebsite()
    {
      var websiteDataId = _httpContextAccessor.HttpContext?.GetWebsite()?.Website.WebsiteData ?? ShortGuid.Empty;
      return GetWebsite(websiteDataId);
    }

    private Task<SuperAwesomeWebsite> GetWebsite(ShortGuid websiteDataId)
    {
      lock (_websites)
      {
        // a failed load (database hiccup, corrupt zip) is not kept: the next request tries again
        if (_websites.TryGetValue(websiteDataId, out var website) && !website.IsFaulted && !website.IsCanceled)
          return website;

        website = GenerateWebsite();
        _websites[websiteDataId] = website;
        return website;
      }

      async Task<SuperAwesomeWebsite> GenerateWebsite()
      {
        var data = await _services.WebsiteData().GetById(websiteDataId);
        return SuperAwesomeWebsite.Create(data, _httpContextAccessor);
      }
    }

    /// <summary>
    /// Drops the unpacked sites no website points to any more. Every upload is a new
    /// WebsiteData document, so without this the previous versions stay in memory forever.
    /// </summary>
    public void Retain(IEnumerable<ShortGuid> websiteDataIdsInUse)
    {
      var inUse = new HashSet<ShortGuid>(websiteDataIdsInUse);
      lock (_websites)
      {
        var unused = new List<ShortGuid>();
        foreach (var id in _websites.Keys)
          if (!inUse.Contains(id))
            unused.Add(id);

        foreach (var id in unused)
          _websites.Remove(id);
      }
    }

    public async Task Update(ShortGuid websiteDataId, WebsiteData data)
    {
      var website = await GetWebsite(websiteDataId);
      website.Update(data);
    }

    /// <summary>
    /// Existence check without touching the response headers (see SuperAwesomeWebsite.GetFileInfo)
    /// </summary>
    public async ValueTask<bool> FileExists(string subpath)
    {
      var website = await GetWebsite();
      return website.FileExists(subpath);
    }

    public IDirectoryContents GetDirectoryContents(string subpath)
    {
      // HACK: Take .Result of Task
      var website = GetWebsite().Result;
      return website.GetDirectoryContents(subpath);
    }

    public IFileInfo GetFileInfo(string subpath)
    {
      // HACK: Take .Result of Task
      var website = GetWebsite().Result;
      return website.GetFileInfo(subpath);
    }

    public IChangeToken Watch(string filter)
    {
      // HACK: Take .Result of Task
      var website = GetWebsite().Result;
      return website.Watch(filter);
    }

  }
}
