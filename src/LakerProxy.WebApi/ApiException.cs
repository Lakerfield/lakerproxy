using System;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using LakerProxy.WebApi.Models;

namespace LakerProxy.WebApi
{
  /// <summary>
  /// A non-success answer of the management api. The message is the detail the server gave
  /// (RFC 7807 problem body), so callers can show it as is.
  /// </summary>
  public class ApiException : Exception
  {
    public HttpStatusCode StatusCode { get; }
    public ApiError? Error { get; }
    public string Body { get; }

    public ApiException(HttpStatusCode statusCode, ApiError? error, string body)
      : base(BuildMessage(statusCode, error, body))
    {
      StatusCode = statusCode;
      Error = error;
      Body = body;
    }

    private static string BuildMessage(HttpStatusCode statusCode, ApiError? error, string body)
    {
      if (error != null)
      {
        var detail = string.IsNullOrWhiteSpace(error.Detail) ? error.Title : error.Detail;
        if (!string.IsNullOrWhiteSpace(detail))
          return detail;
      }
      if (!string.IsNullOrWhiteSpace(body))
        return $"{(int)statusCode} {statusCode}: {body}";
      return $"{(int)statusCode} {statusCode}";
    }

    /// <summary>
    /// Throws for a non-success response, with the problem body parsed when the server sent one
    /// </summary>
    public static async Task EnsureSuccess(HttpResponseMessage response, JsonSerializerOptions jsonOptions)
    {
      if (response.IsSuccessStatusCode)
        return;

      var body = response.Content == null ? "" : await response.Content.ReadAsStringAsync();
      ApiError? error = null;
      if (body.TrimStart().StartsWith("{"))
      {
        try
        {
          error = JsonSerializer.Deserialize<ApiError>(body, jsonOptions);
        }
        catch (JsonException)
        {
          // not a problem body, the raw text goes into the message
        }
      }
      throw new ApiException(response.StatusCode, error, body);
    }
  }
}
