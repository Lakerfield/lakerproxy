using System;
using System.ComponentModel.DataAnnotations;

#if WEBAPI
namespace LakerProxy.WebApi
#else
namespace LakerProxy
#endif
{
  public static partial class Constants
  {
  }

  /// <summary>
  /// One line of an acl (Website.FilterAcl or AclList.Entries): an ip address, a cidr range or
  /// "@name", optionally followed by "# comment". The comment is stored with the line and only
  /// stripped when the line is parsed.
  /// </summary>
  public static class AclEntry
  {
    public const char CommentPrefix = '#';

    /// <summary>
    /// The entry without its comment, trimmed; empty for a blank or comment-only line
    /// </summary>
    public static string StripComment(string entry)
    {
      if (string.IsNullOrEmpty(entry))
        return "";
      var index = entry.IndexOf(CommentPrefix);
      return (index < 0 ? entry : entry.Substring(0, index)).Trim();
    }
  }

  /// <summary>
  /// Syntax of a reference to a named acl list inside Website.FilterAcl: "@name".
  /// Shared by the server (validation, expansion) and the manager (editor hints).
  /// </summary>
  public static class AclLabel
  {
    public const char Prefix = '@';

    /// <summary>
    /// True when the acl entry references a list; name is the lowercase list name
    /// </summary>
    public static bool TryParse(string entry, out string name)
    {
      name = "";
      var value = AclEntry.StripComment(entry);
      if (string.IsNullOrEmpty(value) || value[0] != Prefix)
        return false;
      name = NormalizeName(value.Substring(1));
      return name.Length > 0;
    }

    public static string NormalizeName(string name)
    {
      return (name ?? "").Trim().ToLowerInvariant();
    }

    /// <summary>
    /// A list name is a single word: letters, digits, '-' and '_'
    /// </summary>
    public static bool IsValidName(string name)
    {
      if (string.IsNullOrEmpty(name))
        return false;
      foreach (var c in name)
        if (!char.IsLetterOrDigit(c) && c != '-' && c != '_')
          return false;
      return true;
    }

    public static string Format(string name)
    {
      return Prefix + NormalizeName(name);
    }
  }

  public enum AcmeAccountTypes
  {
    Unknown = 0,
    LetsEncrypt = 1,
    LetsEncryptStaging = 2,
    Custom = 3,

    /// <summary>
    /// Not yet working, "The Key Identifier was not recongnized"
    /// </summary>
    ZeroSsl = 4,
  }

  public enum CertificateStates
  {
    Unknown,
    Requesting,
    Active,
    Expired,
  }

  public enum CertificateScope
  {
    [Display(Name = "none", Order = 0)]
    None,
    [Display(Name = "domain", Order = 1)]
    SingleDomain,
    [Display(Name = "wildcard", Order = 3)]
    Wildcard,
    [Display(Name = "wildcard + apex", Order = 4)]
    WildcardWithApex,
    [Display(Name = "domain + www", Order = 2)]
    DomainWithWww,
  }

  public enum AcmeChallengeType
  {
    Auto = 0,
    Http01 = 1 << 0,
    Dns01 = 1 << 1,
    //TlsAlpn01 = 1 << 2,
    //DnsPersist01= 1 << 3,
  }

  [Flags]
  public enum ApiUserRights
  {
    None = 0,
    Login = 1 << 0,
    DownloadCertificate = 1 << 1,
    ManageWebsites = 1 << 2,
    ManageApiUsers = 1 << 3,
    UploadWebsiteData = 1 << 4,

    RoleCertificate = Login | DownloadCertificate,
    RoleWebsiteDeploy = Login | UploadWebsiteData,
    RoleFullAccess = Login | DownloadCertificate | ManageWebsites,
    RoleAdministrator = RoleFullAccess | ManageApiUsers,
  }

  [Flags]
  public enum ServerServices
  {
    None,
    Proxy = 1 << 0,
    LetsEncrypt = 1 << 1,
  }

  public enum WebsiteKind
  {
    Offline = 0,
    Forward = 1,
    Redirect = 2,
    RedirectPermanent = 3,
    NotFound = 4,
    ForwardWithOriginalHostHeader = 5,
    Info = 7,
    InfoExtended = 8,
    ProxyApi = 9,
    StaticSite = 10,
    SecureServer = 11,
    FilterRedirect = 12,
  }

  public enum DestinationProtocol
  {
    Default = 0,
    Http2 = 2,
    Http3 = 3,
    Http10 = 10,
    Http11 = 11,
  }

  public enum FilterKind
  {
    None = 0,
    AllowAcl = 1,
    BlockAcl = 2,
    AllowAclRedirect = 3,
    BlockAclRedirect = 4,
  }


}
