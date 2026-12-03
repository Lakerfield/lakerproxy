using System;
using System.Collections.Generic;
using LakerProxy.Models;

namespace LakerProxy.ProxyApp.ApiExtensions
{
  /// <summary>
  /// Replaces "@name" entries of a FilterAcl by the entries of the named list. Shared by
  /// the api (read-only FilterAclResolved) and the proxy (acl check on the tls handshake),
  /// so both show and enforce the same addresses. Lines keep their "# comment"; comment-only
  /// lines are dropped. Callers strip the comment before parsing an address.
  /// </summary>
  public static class AclListExpander
  {
    public static List<string> Expand(IEnumerable<string> filterAcl, IReadOnlyDictionary<string, AclList> lists, Action<string> unknownLabel)
    {
      var result = new List<string>();
      if (filterAcl == null)
        return result;

      foreach (var entry in filterAcl)
      {
        if (!AclLabel.TryParse(entry, out var name))
        {
          if (AclEntry.StripComment(entry).Length > 0)
            result.Add(entry.Trim());
          continue;
        }

        if (lists != null && lists.TryGetValue(name, out var list))
        {
          foreach (var listEntry in list.Entries)
            if (AclEntry.StripComment(listEntry).Length > 0)
              result.Add(listEntry.Trim());
        }
        else
        {
          unknownLabel?.Invoke(name);
        }
      }
      return result;
    }
  }
}
