using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using LakerProxy.WebApi.Models;

namespace LakerProxy.WebApi
{
  public class LakerProxyApiClient
  {
    public const string EmptyId = "AAAAAAAAAAAAAAAAAAAAAA";

    private readonly HttpClient _httpClient;
    private readonly LakerProxyApiOptions _options;
    private readonly JsonSerializerOptions _jsonSerializerOptions;
    private HttpClient? _streamingHttpClient;


    public LakerProxyApiClient(LakerProxyApiOptions options, HttpClient? httpClient = null)
    {
      _options = options ?? throw new ArgumentNullException(nameof(options));

      _httpClient = httpClient ?? new HttpClient(new HttpClientHandler()
      {
        AllowAutoRedirect = false,
      });

      if (!string.IsNullOrWhiteSpace(options.ApiBaseUrl))
        _httpClient.BaseAddress = new Uri(options.ApiBaseUrl);
      if (!string.IsNullOrWhiteSpace(options.ApiKey))
        _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("bearer", options.ApiKey);

      _jsonSerializerOptions = new JsonSerializerOptions();
      _jsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
      _jsonSerializerOptions.PropertyNameCaseInsensitive = true;
    }

    /// <summary>
    /// Separate client for long-lived streaming responses (SSE): the default
    /// HttpClient timeout of 100 seconds would abort an open stream.
    /// </summary>
    private HttpClient StreamingHttpClient
    {
      get
      {
        if (_streamingHttpClient != null)
          return _streamingHttpClient;

        var client = new HttpClient(new HttpClientHandler()
        {
          AllowAutoRedirect = false,
        })
        {
          Timeout = Timeout.InfiniteTimeSpan,
        };
        if (!string.IsNullOrWhiteSpace(_options.ApiBaseUrl))
          client.BaseAddress = new Uri(_options.ApiBaseUrl);
        if (!string.IsNullOrWhiteSpace(_options.ApiKey))
          client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("bearer", _options.ApiKey);

        return _streamingHttpClient = client;
      }
    }


    private HttpRequestMessage CreateRequest(HttpMethod method, string url)
    {
      var request = new HttpRequestMessage(method, url);
      return request;
    }

    private HttpRequestMessage CreateRequest<T>(HttpMethod method, string url, T data)
    {
      var request = CreateRequest(method, url);
      request.Content = data.AsJsonStringContent(_jsonSerializerOptions);
      return request;
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string url, byte[] data)
    {
      var request = CreateRequest(method, url);

      var multiPart = new MultipartFormDataContent();
      var fileContent = new ByteArrayContent(data);
      fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse("image/jpeg");
      multiPart.Add(fileContent, "file", "photo.jpg");

      request.Content = multiPart;
      return request;
    }

    #region ApiUser

    public async Task<IReadOnlyCollection<ApiUser>> ApiUserGet()
    {
      var request = CreateRequest(HttpMethod.Get, "/api/v1/apiuser");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var results = await response.Content.ReadFromJsonAsync<List<ApiUser>>(_jsonSerializerOptions);
      return results;
    }

    public async Task<ApiUser> ApiUserGetById(string id)
    {
      var request = CreateRequest(HttpMethod.Get, $"/api/v1/apiuser/{id}");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<ApiUser>(_jsonSerializerOptions);
      return result;
    }

    public async Task<ApiUser> ApiUserPost(ApiUser apiUser)
    {
      var request = CreateRequest(HttpMethod.Post, $"/api/v1/apiuser", apiUser);

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<ApiUser>(_jsonSerializerOptions);
      return result;
    }

    public async Task<ApiUser> ApiUserPut(ApiUser apiUser)
    {
      var request = CreateRequest(HttpMethod.Put, $"/api/v1/apiuser/{apiUser.Id}", apiUser);

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<ApiUser>(_jsonSerializerOptions);
      return result;
    }

    public async Task ApiUserDelete(string id)
    {
      var request = CreateRequest(HttpMethod.Delete, $"/api/v1/apiuser/{id}");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
    }

    #endregion

    #region AclList

    public async Task<IReadOnlyCollection<AclList>> AclListGet()
    {
      var request = CreateRequest(HttpMethod.Get, "/api/v1/acllist");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var results = await response.Content.ReadFromJsonAsync<List<AclList>>(_jsonSerializerOptions);
      return results;
    }

    public async Task<AclList> AclListGetById(string id)
    {
      var request = CreateRequest(HttpMethod.Get, $"/api/v1/acllist/{id}");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<AclList>(_jsonSerializerOptions);
      return result;
    }

    public async Task<AclList> AclListPost(AclList aclList)
    {
      var request = CreateRequest(HttpMethod.Post, "/api/v1/acllist", aclList);

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<AclList>(_jsonSerializerOptions);
      return result;
    }

    public async Task<AclList> AclListPut(AclList aclList)
    {
      var request = CreateRequest(HttpMethod.Put, $"/api/v1/acllist/{aclList.Id}", aclList);

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<AclList>(_jsonSerializerOptions);
      return result;
    }

    /// <summary>
    /// Fails while a website still references the list
    /// </summary>
    public async Task AclListDelete(string id)
    {
      var request = CreateRequest(HttpMethod.Delete, $"/api/v1/acllist/{id}");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
    }

    #endregion

    #region ScanRule

    public async Task<IReadOnlyCollection<ScanRule>> ScanRuleGet()
    {
      var request = CreateRequest(HttpMethod.Get, "/api/v1/scanrule");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var results = await response.Content.ReadFromJsonAsync<List<ScanRule>>(_jsonSerializerOptions);
      return results;
    }

    public async Task<ScanRule> ScanRulePost(ScanRule scanRule)
    {
      var request = CreateRequest(HttpMethod.Post, "/api/v1/scanrule", scanRule);

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<ScanRule>(_jsonSerializerOptions);
      return result;
    }

    public async Task<ScanRule> ScanRulePut(ScanRule scanRule)
    {
      var request = CreateRequest(HttpMethod.Put, $"/api/v1/scanrule/{scanRule.Id}", scanRule);

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<ScanRule>(_jsonSerializerOptions);
      return result;
    }

    public async Task ScanRuleDelete(string id)
    {
      var request = CreateRequest(HttpMethod.Delete, $"/api/v1/scanrule/{id}");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
    }

    /// <summary>
    /// When a scanning address is blocked: score, window and duration, the same on all servers
    /// </summary>
    public async Task<ScanSettings> ScanSettingsGet()
    {
      var request = CreateRequest(HttpMethod.Get, "/api/v1/scanrule/settings");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<ScanSettings>(_jsonSerializerOptions);
      return result;
    }

    public async Task<ScanSettings> ScanSettingsPut(ScanSettings scanSettings)
    {
      var request = CreateRequest(HttpMethod.Put, "/api/v1/scanrule/settings", scanSettings);

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<ScanSettings>(_jsonSerializerOptions);
      return result;
    }

    #endregion

    #region AcmeAccount

    public async Task<IReadOnlyCollection<AcmeAccount>> AcmeAccountGet()
    {
      var request = CreateRequest(HttpMethod.Get, "/api/v1/acmeaccount");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var results = await response.Content.ReadFromJsonAsync<List<AcmeAccount>>(_jsonSerializerOptions);
      return results;
    }

    public async Task<AcmeAccount> AcmeAccountGetById(string id)
    {
      var request = CreateRequest(HttpMethod.Get, $"/api/v1/acmeaccount/{id}");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<AcmeAccount>(_jsonSerializerOptions);
      return result;
    }

    public async Task<AcmeAccount> AcmeAccountPost(AcmeAccount acmeAccount)
    {
      var request = CreateRequest(HttpMethod.Post, $"/api/v1/acmeaccount", acmeAccount);

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<AcmeAccount>(_jsonSerializerOptions);
      return result;
    }

    public async Task<AcmeAccount> AcmeAccountPut(AcmeAccount acmeAccount)
    {
      var request = CreateRequest(HttpMethod.Put, $"/api/v1/acmeaccount/{acmeAccount.Id}", acmeAccount);

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<AcmeAccount>(_jsonSerializerOptions);
      return result;
    }

    #endregion

    #region Server

    /// <summary>
    /// Snapshot of the live traffic counters of the connected server. Cheap enough to poll
    /// every second while a view shows them.
    /// </summary>
    public async Task<ServerTraffic> TrafficGet()
    {
      var request = CreateRequest(HttpMethod.Get, "/api/v1/traffic");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<ServerTraffic>(_jsonSerializerOptions);
      return result;
    }

    /// <summary>
    /// Opens the live request stream (server-sent events) and yields its events until the
    /// connection drops or the token is cancelled: a "start" per request already in progress,
    /// one "live", then every start and end as it happens. Reconnecting is up to the caller.
    /// </summary>
    public async IAsyncEnumerable<RequestEvent> TrafficRequestStream(
      string websiteId = null,
      Action onConnected = null,
      [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
      var url = "/api/v1/traffic/requests/stream";
      if (!string.IsNullOrEmpty(websiteId))
        url += $"?websiteId={Uri.EscapeDataString(websiteId)}";
      var request = CreateRequest(HttpMethod.Get, url);

      using var response = await StreamingHttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      onConnected?.Invoke();

      using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
      using var reader = new StreamReader(stream);

      while (!cancellationToken.IsCancellationRequested)
      {
        var line = await reader.ReadLineAsync(cancellationToken);
        if (line == null)
          yield break; // server closed the stream

        // every event of this stream is a single data line
        if (!line.StartsWith("data:", StringComparison.Ordinal))
          continue;

        var requestEvent = JsonSerializer.Deserialize<RequestEvent>(line.AsSpan(5).TrimStart(), _jsonSerializerOptions);
        if (requestEvent != null)
          yield return requestEvent;
      }
    }

    /// <summary>
    /// Refuses an address or a network on the connected server and drops its open requests.
    /// The address is an ip address (ipv6: its /64) or a network as "address/prefix" (ipv4 /8
    /// to /32, ipv6 /16 to /64); with subnet an address without a prefix means its /24 or /48.
    /// Zero minutes: without an end. With extend a block that exists keeps its
    /// source and reason; a block is never made shorter.
    /// </summary>
    public async Task<BlockAddressResult> TrafficBlock(string address, int minutes, string reason = null, bool subnet = false, bool extend = false)
    {
      var request = CreateRequest(HttpMethod.Post, "/api/v1/traffic/block", new BlockAddressRequest() { Address = address, Minutes = minutes, Reason = reason ?? "", Subnet = subnet, Extend = extend });

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<BlockAddressResult>(_jsonSerializerOptions);
      return result;
    }

    /// <summary>
    /// The blocks in force on the connected server: those made by hand or by the server itself,
    /// soonest to expire first, then the entries of the blocklist feeds (not of a large feed),
    /// plus the status and totals of every feed.
    /// </summary>
    public async Task<BlockedAddresses> TrafficGetBlocks()
    {
      var request = CreateRequest(HttpMethod.Get, "/api/v1/traffic/block");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<BlockedAddresses>(_jsonSerializerOptions);
      return result;
    }

    /// <summary>
    /// Takes an address as the block list gives it: an address, an ipv6 "prefix::/64" or a network "address/prefix".
    /// </summary>
    public async Task<BlockAddressResult> TrafficUnblock(string address)
    {
      var request = CreateRequest(HttpMethod.Delete, $"/api/v1/traffic/block?address={Uri.EscapeDataString(address)}");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<BlockAddressResult>(_jsonSerializerOptions);
      return result;
    }

    public async Task<IReadOnlyCollection<Server>> ServerGet()
    {
      var request = CreateRequest(HttpMethod.Get, "/api/v1/server");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var results = await response.Content.ReadFromJsonAsync<List<Server>>(_jsonSerializerOptions);
      return results;
    }

    public async Task<Server> ServerGetById(string id)
    {
      var request = CreateRequest(HttpMethod.Get, $"/api/v1/server/{id}");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<Server>(_jsonSerializerOptions);
      return result;
    }

    public async Task<Server> ServerPost(Server server)
    {
      var request = CreateRequest(HttpMethod.Post, $"/api/v1/server", server);

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<Server>(_jsonSerializerOptions);
      return result;
    }

    public async Task<Server> ServerPut(Server server)
    {
      var request = CreateRequest(HttpMethod.Put, $"/api/v1/server/{server.Id}", server);

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<Server>(_jsonSerializerOptions);
      return result;
    }

    #endregion

    #region Certificate

    public async Task<Certificate> CertificateGetByName(string domain, string name)
    {
      var request = CreateRequest(HttpMethod.Get, $"/api/v1/certificate/{domain}/{name}");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<Certificate>(_jsonSerializerOptions);
      return result;
    }

    public async Task<Certificate> WebsiteCertificateGetById(string id)
    {
      var request = CreateRequest(HttpMethod.Get, $"/api/v1/websitecertificate/{id}");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<Certificate>(_jsonSerializerOptions);
      return result;
    }

    /// <summary>
    /// Imports a pem certificate chain and key as the active certificate of the website
    /// </summary>
    public async Task<Certificate> WebsiteCertificatePost(string id, Certificate certificate)
    {
      var request = CreateRequest(HttpMethod.Post, $"/api/v1/websitecertificate/{id}", certificate);

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<Certificate>(_jsonSerializerOptions);
      return result;
    }

    #endregion

    #region Website

    public async Task<IReadOnlyCollection<Website>> WebsiteGet()
    {
      var request = CreateRequest(HttpMethod.Get, "/api/v1/website");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var results = await response.Content.ReadFromJsonAsync<List<Website>>(_jsonSerializerOptions);
      return results;
    }

    public async Task<Website> WebsiteGetById(string id)
    {
      var request = CreateRequest(HttpMethod.Get, $"/api/v1/website/{id}");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<Website>(_jsonSerializerOptions);
      return result;
    }

    public async Task<Website> WebsitePost(Website website)
    {
      var request = CreateRequest(HttpMethod.Post, $"/api/v1/website", website);

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<Website>(_jsonSerializerOptions);
      return result;
    }

    public async Task<Website> WebsitePut(Website website)
    {
      var request = CreateRequest(HttpMethod.Put, $"/api/v1/website/{website.Id}", website);

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<Website>(_jsonSerializerOptions);
      return result;
    }

    public async Task WebsiteDelete(string id)
    {
      var request = CreateRequest(HttpMethod.Delete, $"/api/v1/website/{id}");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
    }

    public async Task<Website> WebsiteUploadWebsiteData(string id, string fileName, byte[] zipData)
    {
      var request = CreateRequest(HttpMethod.Post, $"/api/v1/website/{id}/websitedata");

      var multiPart = new MultipartFormDataContent();
      var fileContent = new ByteArrayContent(zipData);
      fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse("application/x-zip-compressed");
      multiPart.Add(fileContent, "file", fileName);
      request.Content = multiPart;

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<Website>(_jsonSerializerOptions);
      return result;
    }

    /// <summary>
    /// Downloads the uploaded static website zip; the file name is the one given at upload
    /// </summary>
    public async Task<WebsiteDataFile> WebsiteDownloadWebsiteData(string id)
    {
      var request = CreateRequest(HttpMethod.Get, $"/api/v1/website/{id}/websitedata");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);

      var disposition = response.Content.Headers.ContentDisposition;
      var fileName = (disposition?.FileNameStar ?? disposition?.FileName ?? "").Trim('"');
      return new WebsiteDataFile()
      {
        FileName = string.IsNullOrWhiteSpace(fileName) ? "website.zip" : fileName,
        Data = await response.Content.ReadAsByteArrayAsync(),
      };
    }

    public async Task<Website> WebsiteDeleteWebsiteData(string id)
    {
      var request = CreateRequest(HttpMethod.Delete, $"/api/v1/website/{id}/websitedata");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var result = await response.Content.ReadFromJsonAsync<Website>(_jsonSerializerOptions);
      return result;
    }

    #endregion

    #region Log

    public async Task<IReadOnlyCollection<LogEntry>> LogGet(DateTime? dateFrom = null, DateTime? dateTill = null, int take = 200)
    {
      var query = $"?take={take}";
      if (dateFrom.HasValue)
        query += $"&dateFrom={Uri.EscapeDataString(dateFrom.Value.ToString("O"))}";
      if (dateTill.HasValue)
        query += $"&dateTill={Uri.EscapeDataString(dateTill.Value.ToString("O"))}";

      var request = CreateRequest(HttpMethod.Get, $"/api/v1/log{query}");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var results = await response.Content.ReadFromJsonAsync<List<LogEntry>>(_jsonSerializerOptions);
      return results;
    }

    /// <summary>
    /// Opens the server-sent events stream and yields log entries until the
    /// connection drops or the token is cancelled. Reconnecting is up to the caller.
    /// </summary>
    public async IAsyncEnumerable<LogEntry> LogStream(
      int history = 100,
      Action? onConnected = null,
      [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
      var request = CreateRequest(HttpMethod.Get, $"/api/v1/log/stream?history={history}");

      using var response = await StreamingHttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      onConnected?.Invoke();

      using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
      using var reader = new StreamReader(stream);

      string? dataBuffer = null;
      while (!cancellationToken.IsCancellationRequested)
      {
        var line = await reader.ReadLineAsync(cancellationToken);
        if (line == null)
          yield break; // server closed the stream

        if (line.Length == 0)
        {
          // blank line = dispatch buffered event
          if (dataBuffer == null)
            continue;
          var entry = JsonSerializer.Deserialize<LogEntry>(dataBuffer, _jsonSerializerOptions);
          dataBuffer = null;
          if (entry != null)
            yield return entry;
          continue;
        }

        if (line[0] == ':')
          continue; // comment / keep-alive

        if (line.StartsWith("data:", StringComparison.Ordinal))
        {
          var payload = line.Substring(5).TrimStart();
          dataBuffer = dataBuffer == null ? payload : dataBuffer + "\n" + payload;
        }
        // other fields (id:, event:, retry:) are ignored for now
      }
    }

    #endregion

    #region AcmeLog

    public async Task<IReadOnlyCollection<AcmeLogEntry>> AcmeLogGet(DateTime? dateFrom = null, DateTime? dateTill = null, string? domain = null, int take = 200)
    {
      var query = $"?take={take}";
      if (dateFrom.HasValue)
        query += $"&dateFrom={Uri.EscapeDataString(dateFrom.Value.ToString("O"))}";
      if (dateTill.HasValue)
        query += $"&dateTill={Uri.EscapeDataString(dateTill.Value.ToString("O"))}";
      if (!string.IsNullOrWhiteSpace(domain))
        query += $"&domain={Uri.EscapeDataString(domain)}";

      var request = CreateRequest(HttpMethod.Get, $"/api/v1/acmelog{query}");

      var response = await _httpClient.SendAsync(request);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      var results = await response.Content.ReadFromJsonAsync<List<AcmeLogEntry>>(_jsonSerializerOptions);
      return results;
    }

    /// <summary>
    /// Opens the server-sent events stream and yields acme log entries until the
    /// connection drops or the token is cancelled. Reconnecting is up to the caller.
    /// </summary>
    public async IAsyncEnumerable<AcmeLogEntry> AcmeLogStream(
      int history = 100,
      string? domain = null,
      Action? onConnected = null,
      [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
      var query = $"?history={history}";
      if (!string.IsNullOrWhiteSpace(domain))
        query += $"&domain={Uri.EscapeDataString(domain)}";

      var request = CreateRequest(HttpMethod.Get, $"/api/v1/acmelog/stream{query}");

      using var response = await StreamingHttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
      await ApiException.EnsureSuccess(response, _jsonSerializerOptions);
      onConnected?.Invoke();

      using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
      using var reader = new StreamReader(stream);

      string? dataBuffer = null;
      while (!cancellationToken.IsCancellationRequested)
      {
        var line = await reader.ReadLineAsync(cancellationToken);
        if (line == null)
          yield break; // server closed the stream

        if (line.Length == 0)
        {
          // blank line = dispatch buffered event
          if (dataBuffer == null)
            continue;
          var entry = JsonSerializer.Deserialize<AcmeLogEntry>(dataBuffer, _jsonSerializerOptions);
          dataBuffer = null;
          if (entry != null)
            yield return entry;
          continue;
        }

        if (line[0] == ':')
          continue; // comment / keep-alive

        if (line.StartsWith("data:", StringComparison.Ordinal))
        {
          var payload = line.Substring(5).TrimStart();
          dataBuffer = dataBuffer == null ? payload : dataBuffer + "\n" + payload;
        }
        // other fields (id:, event:, retry:) are ignored for now
      }
    }

    #endregion


  }
}
