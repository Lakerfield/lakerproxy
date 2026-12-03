using System;
using System.Collections.Generic;
using Lakerfield;

namespace LakerProxy.Models
{
  /// <summary>
  /// A named list of ip addresses and ranges, referenced from Website.FilterAcl as
  /// "@name" so the addresses of e.g. an office are maintained in one place.
  /// </summary>
  public class AclList : IId, ICreatedModified
  {
    public ShortGuid Id { get; set; }

    /// <summary>
    /// Lowercase word without whitespace, unique
    /// </summary>
    public string Name { get; set; } = "";

    /// <summary>
    /// Ip addresses or cidr ranges, no nested labels
    /// </summary>
    private List<string> _entries;
    public List<string> Entries
    {
      get => _entries ??= new List<string>();
      set => _entries = value;
    }

    public string Comments { get; set; } = "";

    public ShortGuid CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public ShortGuid ModifiedBy { get; set; }
    public DateTime ModifiedAt { get; set; }
  }
}
