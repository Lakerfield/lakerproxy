using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using LakerProxy.ProxyApp.Yarp;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace LakerProxy.ProxyApp.Security;

/// <summary>
/// Tests the url of every request against the scan rules (see ScanRuleSet). A hit adds the
/// score of the rule to the address; the request itself goes on to the website. Once the
/// address reaches the threshold within the window it is blocked, on all servers, and that
/// request is refused. Runs after the website was found: a website can opt out of rules.
/// </summary>
public sealed class SuspiciousRequestMiddleware
{
  private const int MaxReasonLength = MaliciousIpBlocklist.MaxReasonLength;

  private readonly RequestDelegate _next;
  private readonly MaliciousIpBlocklist _blocklist;
  private readonly ScanRuleState _rules;
  private readonly ScanScoreTracker _scores;

  public SuspiciousRequestMiddleware(
    RequestDelegate next,
    MaliciousIpBlocklist blocklist,
    ScanRuleState rules,
    ScanScoreTracker scores)
  {
    _next = next;
    _blocklist = blocklist;
    _rules = rules;
    _scores = scores;
  }

  public Task InvokeAsync(HttpContext context)
  {
    var rules = _rules.Current;
    if (rules.IsEmpty)
      return _next(context);

    // the url as it came in: the path of the request is already decoded and cleaned up
    // ("../" is gone), a scan shows in what was actually sent
    var url = context.Features.Get<IHttpRequestFeature>()?.RawTarget;
    if (string.IsNullOrEmpty(url))
      url = context.Request.Path.Value + context.Request.QueryString.Value;

    var matches = rules.Match(url, context.GetWebsite()?.ScanRulesSkipped);
    if (matches == null)
      return _next(context);

    var ip = context.Connection.RemoteIpAddress;
    // an allow listed address is never blocked, so it is not counted either
    if (ip is null || _blocklist.IsAllowed(ip))
      return _next(context);

    var verdict = _scores.Add(ip, matches, rules.Limits);
    if (!verdict.Block)
      return _next(context);

    // the reason is what the list of blocked addresses shows: which rules, and the request
    // that went over the threshold. Host and url come from the sender: cut off and cleaned
    var reason = Clean($"{verdict.Codes} (score {verdict.Score}): {context.Request.Method} {context.Request.Host.Host}{url}");
    if (verdict.Permanent)
      _blocklist.BlockPermanently(ip, BlockSource.Scan, reason);
    else
      _blocklist.Block(ip, rules.Limits.BlockDuration, BlockSource.Scan, reason);

    Console.WriteLine($"SCAN-BLOCK:  {ip} {(verdict.Permanent ? "permanent" : $"{rules.Limits.BlockDuration.TotalMinutes:0} min")}, {reason}");

    context.Response.StatusCode = StatusCodes.Status403Forbidden;
    return Task.CompletedTask;
  }

  private static string Clean(string text)
  {
    if (text.Length > MaxReasonLength)
      text = text.Substring(0, MaxReasonLength);
    if (!text.Any(char.IsControl))
      return text;

    var builder = new StringBuilder(text.Length);
    foreach (var c in text)
      builder.Append(char.IsControl(c) ? '?' : c);
    return builder.ToString();
  }
}
