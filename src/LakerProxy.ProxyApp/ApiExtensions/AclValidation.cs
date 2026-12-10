using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lakerfield;
using Lakerfield.Runtime;

namespace LakerProxy.ProxyApp.ApiExtensions
{
  /// <summary>
  /// Checks the lines of an acl as typed in the manager (Website.FilterAcl, Server.AllowAcl).
  /// </summary>
  public static class AclValidation
  {
    /// <summary>
    /// Every entry is an ip address, a cidr range or "@name" of an existing acl list, optionally
    /// followed by "# comment". Lines are stored as typed (comments included), blank lines dropped.
    /// </summary>
    public static async Task<List<string>> Test(AppServices services, IEnumerable<string> acls, string field)
    {
      var result = new List<string>();
      foreach (var line in (acls ?? Enumerable.Empty<string>()).Select(a => (a ?? "").Trim()).Where(a => a.Length > 0))
      {
        var acl = AclEntry.StripComment(line);
        if (acl.Length == 0)
        {
          // comment-only line, kept for the reader
          result.Add(line);
          continue;
        }

        if (AclLabel.TryParse(acl, out var name))
        {
          if (await services.AclList().Find(name) == null)
            throw new OperationAbortedException($"Unknown acl list '{AclLabel.Format(name)}' in {field}");
          result.Add(line);
          continue;
        }

        if (!Yarp.AclNetwork.TryParse(acl, out _))
          throw new OperationAbortedException($"Cannot parse {field} {acl}");
        result.Add(line);
      }
      return result;
    }
  }
}
