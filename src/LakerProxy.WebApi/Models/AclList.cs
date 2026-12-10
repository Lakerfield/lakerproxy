using System.Collections.Generic;

namespace LakerProxy.WebApi.Models
{
  /// <summary>
  /// A named list of ip addresses and ranges; a website references it in FilterAcl as "@name"
  /// </summary>
  public class AclList
  {
    public string Id { get; set; } = "";

    /// <summary>
    /// Lowercase word: letters, digits, '-' and '_'
    /// </summary>
    public string Name { get; set; } = "";

    private List<string> _entries;
    /// <summary>
    /// Ip addresses or cidr ranges, one per entry, no nested labels
    /// </summary>
    public List<string> Entries
    {
      get => _entries ??= new List<string>();
      set => _entries = value;
    }

    public string Comments { get; set; } = "";

    private List<string> _usedBy;
    /// <summary>
    /// Read-only: hostnames of the websites whose FilterAcl references this list, and
    /// "server name" for a server that has it in its allow list
    /// </summary>
    public List<string> UsedBy
    {
      get => _usedBy ??= new List<string>();
      set => _usedBy = value;
    }

    public AclList Clone()
    {
      var clone = (AclList)MemberwiseClone();
      clone.Entries = new List<string>(Entries);
      clone.UsedBy = new List<string>(UsedBy);
      return clone;
    }
  }
}
