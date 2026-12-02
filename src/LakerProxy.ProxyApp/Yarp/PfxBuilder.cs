using System;
using System.Security.Cryptography.X509Certificates;

namespace LakerProxy.ProxyApp.Yarp
{
  public static class PfxBuilder
  {
    /// <summary>
    /// Builds the pfx stored next to the pem data: leaf certificate with its private key
    /// first, then the intermediates of the chain. Throws when the key does not belong to
    /// the leaf certificate.
    /// </summary>
    public static byte[] Build(string pemChain, string pemKey, string password, out X509Certificate2 leaf)
    {
      // leaf certificate coupled to the private key
      leaf = X509Certificate2.CreateFromPem(pemChain, pemKey);

      // all CERTIFICATE blocks of the chain
      var chainCerts = new X509Certificate2Collection();
      chainCerts.ImportFromPem(pemChain);

      var pfxCerts = new X509Certificate2Collection
      {
        leaf
      };

      foreach (var cert in chainCerts)
        if (!string.Equals(cert.Thumbprint, leaf.Thumbprint, StringComparison.OrdinalIgnoreCase))
          pfxCerts.Add(cert);

      return pfxCerts.Export(X509ContentType.Pkcs12, password);
    }
  }
}
