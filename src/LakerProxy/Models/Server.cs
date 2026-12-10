using System;
using System.Collections.Generic;
using Lakerfield;

namespace LakerProxy.Models
{
  public class Server : IId
  {
    public ShortGuid Id { get; set; }

    public string Name { get; set; }
    public string Hostname { get; set; }
    public string AcmeChallengeZone { get; set; }

    public ShortGuid AcmeAccount { get; set; }
    public ServerServices Services { get; set; }

    /// <summary>
    /// While set, the LetsEncrypt service only renews websites with ForceRenew set and
    /// reports the websites it would otherwise have renewed. Used to migrate websites
    /// to the acme dns-01 delegation one at a time.
    /// </summary>
    public bool CertificateRenewalPaused { get; set; }

    public string Comments { get; set; }

    /// <summary>
    /// Addresses this server never blocks, next to the allow list of its configuration file:
    /// ip addresses, cidr ranges or "@name" references to an acl list, as in Website.FilterAcl.
    /// </summary>
    private List<string> _allowAcl;
    public List<string> AllowAcl
    {
      get => _allowAcl ??= new List<string>();
      set => _allowAcl = value;
    }

    private List<CertificateData> _certificates;
    public List<CertificateData> Certificates
    {
      get => _certificates ??= new List<CertificateData>();
      set => _certificates = value;
    }

    public ShortGuid CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public ShortGuid ModifiedBy { get; set; }
    public DateTime ModifiedAt { get; set; }



    public class CertificateData
    {
      public DateTime ValidFrom { get; set; }
      public DateTime ValidTill { get; set; }

      public CertificateStates State { get; set; }

      public byte[] CertificatePfx { get; set; }
    }

  }
}
