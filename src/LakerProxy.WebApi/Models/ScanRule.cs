using System.Collections.Generic;
using System.Linq;

namespace LakerProxy.WebApi.Models
{
  /// <summary>
  /// Recognises requests of a scanner by their url. Every hit adds the score to the address
  /// it came from; an address that reaches the threshold of ScanSettings is blocked.
  /// </summary>
  public class ScanRule
  {
    public string Id { get; set; } = "";

    /// <summary>
    /// Lowercase word: letters, digits, '-' and '_'. A website opts out of the rule by this code
    /// </summary>
    public string Code { get; set; } = "";

    public string Name { get; set; } = "";

    public bool Enabled { get; set; } = true;

    private List<string> _patterns;
    /// <summary>
    /// Texts to look for in the url (path and query), case does not matter: one of them is
    /// enough. With a regex as well they are the cheap first check for it.
    /// </summary>
    public List<string> Patterns
    {
      get => _patterns ??= new List<string>();
      set => _patterns = value;
    }

    /// <summary>
    /// Optional, .NET syntax without backreferences and lookarounds, case does not matter.
    /// Has to match as well when there are patterns; without patterns it is tested on every request.
    /// </summary>
    public string Regex { get; set; } = "";

    /// <summary>What one hit adds to the score of the address</summary>
    public int Score { get; set; }

    /// <summary>A block this rule had a part in has no end</summary>
    public bool BlockPermanently { get; set; }

    public string Comments { get; set; } = "";

    private List<string> _skippedBy;
    /// <summary>
    /// Read-only: hostnames of the websites that opted out of this rule
    /// </summary>
    public List<string> SkippedBy
    {
      get => _skippedBy ??= new List<string>();
      set => _skippedBy = value;
    }

    public ScanRule Clone()
    {
      var clone = (ScanRule)MemberwiseClone();
      clone.Patterns = Patterns.ToList();
      clone.SkippedBy = SkippedBy.ToList();
      return clone;
    }
  }

  /// <summary>
  /// When a scanning address is blocked, the same on all servers
  /// </summary>
  public class ScanSettings
  {
    /// <summary>The score an address has to reach</summary>
    public int Threshold { get; set; } = 100;

    /// <summary>Within this many seconds, counted from its first hit</summary>
    public int WindowSeconds { get; set; } = 300;

    /// <summary>How long it is blocked then</summary>
    public int BlockMinutes { get; set; } = 1440;
  }
}
