using System;
using System.Collections.Generic;
using Lakerfield;

namespace LakerProxy.Models
{
  /// <summary>
  /// Recognises requests of a scanner by their url. Every hit adds the score of the rule to
  /// the address it came from; an address that reaches the threshold of ScanSettings within
  /// the window is blocked. A website can opt out of a rule (Website.ScanRulesSkipped).
  /// </summary>
  public class ScanRule : IId, ICreatedModified
  {
    public ShortGuid Id { get; set; }

    /// <summary>
    /// Lowercase word without whitespace, unique; shown as the cause of a block
    /// </summary>
    public string Code { get; set; } = "";

    public string Name { get; set; } = "";

    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Texts to look for in the url (path and query), case does not matter: one of them is
    /// enough. With a regex as well they are the cheap first check for it.
    /// </summary>
    private List<string> _patterns;
    public List<string> Patterns
    {
      get => _patterns ??= new List<string>();
      set => _patterns = value;
    }

    /// <summary>
    /// Optional. Has to match as well when there are patterns; without patterns it is
    /// tested on every request.
    /// </summary>
    public string Regex { get; set; } = "";

    /// <summary>What one hit adds to the score of the address</summary>
    public int Score { get; set; }

    /// <summary>
    /// A block this rule had a part in has no end, instead of the duration of ScanSettings
    /// </summary>
    public bool BlockPermanently { get; set; }

    public string Comments { get; set; } = "";

    public ShortGuid CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public ShortGuid ModifiedBy { get; set; }
    public DateTime ModifiedAt { get; set; }
  }

  /// <summary>
  /// When a scanning address is blocked; one document for all servers.
  /// </summary>
  public class ScanSettings : IId
  {
    public ShortGuid Id { get; set; }

    /// <summary>The score an address has to reach</summary>
    public int Threshold { get; set; } = 100;

    /// <summary>Within this many seconds, counted from its first hit</summary>
    public int WindowSeconds { get; set; } = 300;

    /// <summary>How long it is blocked then</summary>
    public int BlockMinutes { get; set; } = 1440;
  }

  /// <summary>
  /// The scan rules a new installation starts with: created once, when the database holds no
  /// scan settings yet. After that the rules are maintained in the manager.
  /// </summary>
  public static class ScanRuleDefaults
  {
    public static List<ScanRule> Create()
    {
      return new List<ScanRule>()
      {
        new ScanRule()
        {
          Code = "php",
          Name = "PHP",
          Patterns = new List<string>() { ".php", "/wp-", "/xmlrpc" },
          Score = 30
        },

        new ScanRule()
        {
          Code = "git",
          Name = "Git repo",
          Patterns = new List<string>() { "/.git" },
          Score = 80
        },

        new ScanRule()
        {
          Code = "env",
          Name = "Environment settings",
          Patterns = new List<string>() { "/.env" },
          Score = 80
        },

        new ScanRule()
        {
          Code = "div",
          Name = "Diversen",
          Patterns = new List<string>() { "/.ssh", "/.aws", "/.svn", "/phpmyadmin", "/web.config", "/appsettings", "/cgi-bin", "/boaform" },
          Score = 20
        },

        new ScanRule()
        {
          Code = "dir",
          Name = "Directory traversal",
          Patterns = new List<string>() { "../" },
          Score = 50
        },

        new ScanRule()
        {
          Code = "cve-2026-142748",
          Name = "NemesIIS, ASP.NET Framework RCE",
          // the patterns let only urls with a quote or an escape through to the regex
          Patterns = new List<string>() { "%", "\"", "“", "”", "＂" },
          Regex = @"([""\x93\x94]|“|”|＂|%u(0022|201[cd]|ff02))\s*(,|，|%u(002|ff0)c)\s*(\d|０|１|２|３|４|５|６|７|８|９|%u(003|ff1)\d)+((u|%u00[57]5)?([sil]|%u00([46][9c]|[57]3))|[%&]|%u002[56])?\s*(\)|）|%u(002|ff0)9)\s*([\0\r\n\x85]|\u0085|
|
|%u(000[0ad]|0085|202[89]))",
          Score = 100,
          BlockPermanently = true,
          Comments = "Signature taken from the Azure WAF mitigation for CVE-2026-142748. Not complete protection: patching remains required.",
        },
      };
    }
  }
}
