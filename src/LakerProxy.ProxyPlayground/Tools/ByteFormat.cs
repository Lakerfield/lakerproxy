using System.Globalization;

namespace LakerProxy.ProxyPlayground.Tools
{
  public static class ByteFormat
  {
    /// <summary>
    /// 0 B, 12.3 KB, 1.2 MB, 3.4 GB (1024 based, one decimal above bytes)
    /// </summary>
    public static string Format(double bytes)
    {
      if (bytes < 1024)
        return $"{bytes:0} B";
      if (bytes < 1024 * 1024)
        return (bytes / 1024).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
      if (bytes < 1024 * 1024 * 1024)
        return (bytes / (1024 * 1024)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
      return (bytes / (1024.0 * 1024 * 1024)).ToString("0.0", CultureInfo.InvariantCulture) + " GB";
    }
  }
}
