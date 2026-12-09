using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using LakerProxy.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace LakerProxy.ProxyApp.Providers
{
  public class SuperAwesomeWebsite : IFileProvider
  {
    private readonly IHttpContextAccessor _httpContextAccessor;

    private CancellationTokenSource _changeTokenSource;
    private IChangeToken _changeToken;
    private Dictionary<string, FileVariants> _files;


    public static SuperAwesomeWebsite Create(WebsiteData data, IHttpContextAccessor httpContextAccessor)
    {
      var result = new SuperAwesomeWebsite(httpContextAccessor);
      result.Update(data);
      return result;
    }

    private SuperAwesomeWebsite(IHttpContextAccessor httpContextAccessor)
    {
      _httpContextAccessor = httpContextAccessor;
    }

    public void Update(WebsiteData website)
    {
      var files = new Dictionary<string, FileVariants>(StringComparer.Ordinal);
      if (website != null && website.Data != null && website.Data.Length > 0)
      {
        using (var archive = new ZipArchive(
                 stream: new MemoryStream(website.Data),
                 mode: ZipArchiveMode.Read,
                 leaveOpen: false))
        {
          foreach (var entry in archive.Entries)
          {
            var variants = new FileVariants { Plain = new VirtualFile(entry, VirtualFileEncoding.None) };

            // a zip can hold the same name twice: the first one wins
            if (!files.TryAdd(variants.Plain.PhysicalPathInt, variants))
              continue;

            if (entry.IsDirectory())
              continue;

            var name = entry.Name;
            if (HasSuffix(name, ".js") ||
                HasSuffix(name, ".html") ||
                HasSuffix(name, ".svg") ||
                HasSuffix(name, ".css") ||
                HasSuffix(name, ".json") ||
                HasSuffix(name, ".webmanifest"))
            {
              variants.Gzip = new VirtualFile(entry, VirtualFileEncoding.Gzip);
              variants.Brotli = new VirtualFile(entry, VirtualFileEncoding.Brotli);
            }
          }
        }
      }

      _files = files;
      _changeTokenSource?.Cancel();
      _changeTokenSource = new CancellationTokenSource();
      _changeToken = new CancellationChangeToken(_changeTokenSource.Token);
    }



    public IFileInfo GetFileInfo(string subpath)
    {
      var context = _httpContextAccessor.HttpContext;
      var path = subpath.TrimStart('/');

      // look the file up first: the response headers are only set for a file that is served,
      // otherwise the 404 for a missing .js would go out with a one year Cache-Control
      if (!_files.TryGetValue(path, out var variants))
        return new NotFoundVirtualFile(path);

      IFileInfo file = variants.Plain;
      string contentEncoding = null;
      var hasCompressedVariant = variants.Brotli != null || variants.Gzip != null;
      if (hasCompressedVariant && context.Request.Headers.TryGetValue("Accept-Encoding", out var encodings))
      {
        if (variants.Brotli != null && encodings.Any(encoding => encoding.Contains("br")))
        {
          file = variants.Brotli;
          contentEncoding = "br";
        }
        else if (variants.Gzip != null && encodings.Any(encoding => encoding.Contains("gzip")))
        {
          file = variants.Gzip;
          contentEncoding = "gzip";
        }
      }

      if (HasSuffix(path, ".js"))
      {
        if (HasSuffix(path, "service-worker.js"))
          context.Response.Headers[HeaderNames.CacheControl] = "no-store";
        else
          //https://developers.google.com/web/tools/lighthouse/audits/cache-policy
          context.Response.Headers[HeaderNames.CacheControl] = "max-age=31536000";
      }

      if (HasSuffix(path, ".png") ||
          HasSuffix(path, ".jpg") ||
          HasSuffix(path, ".woff2") ||
          HasSuffix(path, ".ttf") ||
          HasSuffix(path, ".eot") ||
          HasSuffix(path, ".svg"))
      {
        context.Response.Headers[HeaderNames.CacheControl] = "max-age=604800";
      }

      if (HasSuffix(path, ".html"))
      {
        context.Response.Headers[HeaderNames.CacheControl] = "no-store";
      }

      if (contentEncoding != null)
        context.Response.Headers[HeaderNames.ContentEncoding] = contentEncoding;

      // the answer depends on Accept-Encoding whenever a compressed variant exists, also when
      // the plain file is served: a shared cache must not hand that one to everybody
      if (hasCompressedVariant)
        context.Response.Headers[HeaderNames.Vary] = "Accept-Encoding";
#if DEBUG
      context.Response.Headers["X-File"] = $"{contentEncoding} version served";
#endif
      return file;
    }

    // extensions are matched case-insensitively, both for what to compress and for the cache headers
    private static bool HasSuffix(string value, string suffix) => value.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True when the zip contains a file (not a directory entry) at this path. Unlike GetFileInfo this has no side effects on the response.
    /// </summary>
    public bool FileExists(string subpath)
    {
      var path = subpath.TrimStart('/');
      return _files.TryGetValue(path, out var variants) && !variants.Plain.IsDirectory;
    }

    public IDirectoryContents GetDirectoryContents(string subpath)
    {
      // todo implement filter files on directory, for directory browsing
      return VirtualDirectory.Empty;
    }

    public IChangeToken Watch(string filter)
    {
      return _changeToken;
    }



    private enum VirtualFileEncoding
    {
      None,
      Gzip,
      Brotli,
    }

    private sealed class FileVariants
    {
      public VirtualFile Plain;
      public VirtualFile Gzip;
      public VirtualFile Brotli;
    }

    private class VirtualFile : IFileInfo
    {
      private readonly byte[] _data;

      public bool Exists => true;
      public long Length { get; }
      public string PhysicalPathInt { get; }
      string IFileInfo.PhysicalPath => null;
      public string Name { get; }
      public DateTimeOffset LastModified { get; }
      public bool IsDirectory { get; }

      public VirtualFile(ZipArchiveEntry entry, VirtualFileEncoding encoding)
      {
        IsDirectory = entry.IsDirectory();
        if (IsDirectory)
        {
          PhysicalPathInt = entry.FullName.Replace('\\', '/');
          Name = Path.GetFileName(PhysicalPathInt);
          Length = -1;
        }
        else
        {
          if (encoding == VirtualFileEncoding.Brotli)
          {
            Name = entry.Name + ".br";
            PhysicalPathInt = (entry.FullName + ".br").Replace('\\', '/');
            using (var stream = entry.Open())
            {
              using (var ms = new MemoryStream())
              {
                using (var brStream = new BrotliStream(ms, CompressionLevel.Fastest))
                  stream.CopyTo(brStream);
                _data = ms.ToArray();
              }
            }

            Length = _data.LongLength;
          }
          else if (encoding == VirtualFileEncoding.Gzip)
          {
            Name = entry.Name + ".gz";
            PhysicalPathInt = (entry.FullName + ".gz").Replace('\\', '/');
            using (var stream = entry.Open())
            {
              using (var ms = new MemoryStream())
              {
                using (var gzipStream = new GZipStream(ms, CompressionLevel.Fastest))
                  stream.CopyTo(gzipStream);
                _data = ms.ToArray();
              }
            }

            Length = _data.LongLength;
          }
          else
          {
            Name = entry.Name;
            PhysicalPathInt = entry.FullName.Replace('\\', '/');
            using (var stream = entry.Open())
            {
              using (var ms = new MemoryStream())
              {
                stream.CopyTo(ms);
                _data = ms.ToArray();
              }
            }
            Length = _data.LongLength;
          }
        }

        LastModified = entry.LastWriteTime;
      }

      public Stream CreateReadStream()
      {
        if (IsDirectory)
          throw new InvalidOperationException("Cannot create a stream for a directory.");
        return new MemoryStream(_data);
      }

      public override string ToString()
      {
        return PhysicalPathInt;
      }
    }



    private class NotFoundVirtualFile : IFileInfo
    {
      public bool Exists => false;
      public long Length => -1;
      public string PhysicalPath { get; }
      public string Name { get; }
      public DateTimeOffset LastModified => DateTimeOffset.MinValue;
      public bool IsDirectory => false;

      public NotFoundVirtualFile(string path)
      {
        PhysicalPath = path;
        Name = Path.GetFileName(path);
      }

      public Stream CreateReadStream()
      {
        throw new NotImplementedException();
      }
    }



    private class VirtualDirectory : IDirectoryContents
    {
      private readonly IFileInfo[] _files;

      public bool Exists => _files.Length > 0;

      private VirtualDirectory(params IFileInfo[] files)
      {
        _files = files;
      }

      public IEnumerator<IFileInfo> GetEnumerator()
      {
        return ((IEnumerable<IFileInfo>)_files).GetEnumerator();
      }

      IEnumerator IEnumerable.GetEnumerator()
      {
        return GetEnumerator();
      }

      public static readonly VirtualDirectory Empty = new VirtualDirectory();

    }
  }

  public static class SuperAwesomeFileProviderExtensions
  {
    public static bool IsDirectory(this ZipArchiveEntry entry)
      => string.IsNullOrEmpty(entry.Name);
  }
}
