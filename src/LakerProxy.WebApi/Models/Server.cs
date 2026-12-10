namespace LakerProxy.WebApi.Models
{
  public class Server
  {
    public string Id { get; set; } = "";

    public string Name { get; set; } = "";
    public string Hostname { get; set; } = "";
    public string AcmeChallengeZone { get; set; } = "";

    public ServerServices Services { get; set; }

    /// <summary>
    /// AcmeAccount code
    /// </summary>
    public string AcmeAccount { get; set; } = "";

    /// <summary>
    /// Only websites with ForceRenew are renewed while this is set.
    /// </summary>
    public bool CertificateRenewalPaused { get; set; }

    public string Comments { get; set; } = "";

    private System.Collections.Generic.List<string> _allowAcl;
    /// <summary>
    /// Addresses this server never blocks, next to the allow list of its configuration file:
    /// ip addresses, cidr ranges or "@name" references to an acl list
    /// </summary>
    public System.Collections.Generic.List<string> AllowAcl
    {
      get => _allowAcl ??= new System.Collections.Generic.List<string>();
      set => _allowAcl = value;
    }



    public Server Clone()
    {
      return (Server)MemberwiseClone();
    }
  }
}
