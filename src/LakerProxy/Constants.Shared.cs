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

  // [Display] names and order are used by the manager; member names are part of the api json and
  // the export files, so members are never renamed
  public enum WebsiteKind
  {
    [Display(Name = "offline", Order = 0)]
    Offline = 0,
    [Display(Name = "forward", Order = 1)]
    Forward = 1,
    [Display(Name = "redirect (temporary)", Order = 3)]
    Redirect = 2,
    [Display(Name = "redirect (permanent)", Order = 4)]
    RedirectPermanent = 3,
    [Display(Name = "not found (404)", Order = 7)]
    NotFound = 4,
    [Display(Name = "forward with original host header", Order = 2)]
    ForwardWithOriginalHostHeader = 5,
    [Display(Name = "info (client ip)", Order = 8)]
    Info = 7,
    [Display(Name = "info extended (server status)", Order = 9)]
    InfoExtended = 8,
    [Display(Name = "proxy api", Order = 10)]
    ProxyApi = 9,
    [Display(Name = "static site", Order = 5)]
    StaticSite = 10,
    [Display(Name = "secure server (certificate only)", Order = 11)]
    SecureServer = 11,
    [Display(Name = "filter redirect", Order = 6)]
    FilterRedirect = 12,
  }

  public enum DestinationProtocol
  {
    [Display(Name = "default (http/2 or lower)", Order = 0)]
    Default = 0,
    [Display(Name = "http/2", Order = 3)]
    Http2 = 2,
    [Display(Name = "http/3", Order = 4)]
    Http3 = 3,
    [Display(Name = "http/1.0", Order = 1)]
    Http10 = 10,
    [Display(Name = "http/1.1", Order = 2)]
    Http11 = 11,
  }

  public enum FilterKind
  {
    [Display(Name = "none", Order = 0)]
    None = 0,
    [Display(Name = "allow acl only", Order = 1)]
    AllowAcl = 1,
    [Display(Name = "block acl", Order = 3)]
    BlockAcl = 2,
    [Display(Name = "allow acl only, redirect others", Order = 2)]
    AllowAclRedirect = 3,
    [Display(Name = "block acl, redirect blocked", Order = 4)]
    BlockAclRedirect = 4,
  }


}
