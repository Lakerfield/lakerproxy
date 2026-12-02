using System;

namespace LakerProxy.WebApi.Models
{
  /// <summary>
  /// File format of a website export: configuration, the active certificate with its key
  /// and the uploaded static zip. Written by the manager (export) and read back by it
  /// (import on any proxy server), so it doubles as a per-website backup.
  /// Server names and the acme account code travel as-is; on import unknown names fall
  /// back to the receiving server and its acme account, like creating a new website.
  /// </summary>
  public class WebsiteExport
  {
    public const string CurrentFormat = "lakerproxy-website";
    public const int CurrentVersion = 1;

    public string Format { get; set; } = CurrentFormat;
    public int Version { get; set; } = CurrentVersion;

    public DateTime ExportedAt { get; set; }

    /// <summary>
    /// Description and url of the proxy server the export was taken from (informational)
    /// </summary>
    public string ExportedFrom { get; set; } = "";

    public Website Website { get; set; }

    /// <summary>
    /// Active certificate with pem chain and key; null when the website had none
    /// </summary>
    public Certificate Certificate { get; set; }

    /// <summary>
    /// Uploaded static website zip; null when the website had none
    /// </summary>
    public WebsiteDataFile WebsiteData { get; set; }
  }

  public class WebsiteDataFile
  {
    public string FileName { get; set; } = "";
    public byte[] Data { get; set; } = { };
  }
}
