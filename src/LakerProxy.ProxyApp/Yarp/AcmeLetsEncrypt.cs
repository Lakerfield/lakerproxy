using System;
using System.Net.Http;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using Lakerfield;
using Lakerfield.Acme;
using Lakerfield.Acme.Models;
using LakerProxy.Models;

namespace LakerProxy.ProxyApp.Yarp
{
  public class AcmeLetsEncrypt
  {
    private readonly WebsiteSelector _provider;
    private readonly WebsiteWithCertificate _context;
    private readonly string _pfxPassword;
    private readonly IAcmeDnsChallengeStore _dnsChallengeStore;

    public AcmeLetsEncrypt(WebsiteSelector provider, WebsiteWithCertificate context, string pfxPassword, IAcmeDnsChallengeStore dnsChallengeStore)
    {
      _provider = provider;
      _context = context;
      _pfxPassword = pfxPassword;
      _dnsChallengeStore = dnsChallengeStore;
    }

    private string[] GetHostnamesForScope(string hostname, CertificateScope scope)
    {
      switch (scope)
      {
        case CertificateScope.SingleDomain:
          return [hostname];

        case CertificateScope.Wildcard:
          return [$"*.{hostname}"];

        case CertificateScope.WildcardWithApex:
          return [hostname, $"*.{hostname}"];

        case CertificateScope.DomainWithWww:
          return [hostname, $"www.{hostname}"];

        default:
          throw new ArgumentOutOfRangeException(nameof(scope), _context.Website.Scope, "Unknown certificate scope");
      }
    }

    public async Task Execute(Func<(string domain, string step, string message), Task> writeLog)
    {
      var website = _context.Website;
      var hostname = website.Hostname;

      var account = await GetAccount();
      if (TryConvertLegacyKey(account.Key, out var pkcs8Key))
      {
        await writeLog((hostname, "0", $"Converting account key of {account.Code} from legacy PEM to PKCS#8..."));
        account.Key = pkcs8Key;
        await _provider.SetAccount(account, _context);
      }

      var acmeClient = await GetInitializedClient(account);

      if (string.IsNullOrWhiteSpace(account.AccountUrl))
      {
        // the previous version only stored the key; the acme server returns the existing
        // account (200 + its url) for a newAccount request signed with a known key
        await writeLog((hostname, "0", $"Looking up account url of {account.Code} by its key..."));
        acmeClient.LoadAccountKey(account.Key.FromPem());
        var existing = await acmeClient.CreateAccountAsync(null, termsOfServiceAgreed: true);
        if (string.IsNullOrWhiteSpace(existing.Url))
          throw new Exception($"Acme server returned no account url for the key of account {account.Code}");

        await writeLog((hostname, "0", $"Account url: {existing.Url}"));
        account.AccountUrl = existing.Url;
        await _provider.SetAccount(account, _context);
      }

      await acmeClient.LoadAccountAsync(account.AccountUrl, account.Key.FromPem());

      var hostnames = GetHostnamesForScope(hostname, website.Scope);

      await writeLog((hostname, "1", $"Creating order for {string.Join(", ", hostnames)}..."));
      var acmeOrder = await acmeClient.CreateOrderAsync(hostnames);

      await writeLog((hostname, "2", "Processing authorizations..."));
      for (int i = 0; i < acmeOrder.Authorizations.Count; i++)
      {
        await writeLog((hostname, "2", $"Processing authorization {i+1} of {acmeOrder.Authorizations.Count}..."));

        var authz = await acmeClient.GetAuthorizationAsync(acmeOrder.Authorizations[i]);
        if (authz.Status == "valid")
        {
          await writeLog((hostname, "2", $"Authorization {i + 1} already valid, skipping challenges"));
          continue;
        }

        Challenge? http01Challenge = null;
        Challenge? dns01Challenge = null;
        Challenge? tlsAlpn01Challenge = null;
        foreach (var challenge in authz.Challenges)
        {
          await writeLog((hostname, "3", $"Challenge type: {challenge.Type}, status: {challenge.Status}"));

          // Select the HTTP-01 challenge
          if (challenge.Type == "http-01")
            http01Challenge = challenge;

          // Select the DNS-01 challenge
          if (challenge.Type == "dns-01")
            dns01Challenge = challenge;

          // Select the TLS-ALPN-01 challenge
          if (challenge.Type == "tls-alpn-01")
            tlsAlpn01Challenge = challenge;
        }

        if (http01Challenge != null)
        {
          var token = http01Challenge.Token!;
          var keyAuthValue = acmeClient.GetHttpChallengeValue(token);
          var challengeUrl = $"http://{authz.Identifier}/.well-known/acme-challenge/{token}";

          await writeLog((hostname, "4", $"HTTP-01 Challenge: {challengeUrl}"));
          if (http01Challenge.Status == "valid")
          {
            await writeLog((hostname, "4", $"HTTP-01 Challenge already valid, skipping validation."));
            continue;
          }

          // Register the token with the local web app so the ACME server can fetch it.
          var acmeValidation = new AcmeValidation(
            token: http01Challenge.Token,
            challenge: keyAuthValue,
            validationCount: 3);
          _context.AcmeValidation = acmeValidation;
          try
          {
            await writeLog((hostname, "4", $"Validating challenge..."));
            await acmeClient.ValidateChallengeAsync(http01Challenge.Url!);
            await writeLog((hostname, "4", $"Waiting for challenge validation..."));

            var validatedChallenge = await acmeClient.WaitForChallengeValidAsync(http01Challenge.Url!);
            await writeLog((hostname, "4", $"Challenge status: {validatedChallenge.Status}"));
          }
          finally
          {
            _context.AcmeValidation = default;
            acmeValidation.Dispose();//TODO remove taskcompletionsource
          }
          continue;
        }

        // DNS-01 example
        if (dns01Challenge != null)
        {
          //TODO test CNAME forward

          var dnsValue = dns01Challenge.Token != null
            ? acmeClient.GetDnsChallengeValue(dns01Challenge.Token!)
            : "n/a";
          var dnsDomain = LakerfieldAcmeClient.GetDnsValidationDomain(authz.Identifier);
          var forwardLabel = LakerfieldAcmeClient.GetDnsValidationForwardLabel(authz.Identifier);
          var forwardedTxtRecord = $"{forwardLabel}.{Program.Server.AcmeChallengeZone}";

          await writeLog((hostname, "4", $"DNS-01 Challenge: {dnsValue} @ {forwardedTxtRecord}"));
          if (dns01Challenge.Status == "valid")
          {
            await writeLog((hostname, "4", $"DNS-01 Challenge already valid, skipping validation."));
            continue;
          }

          // Register the token with the local dns so the ACME server can fetch it.
          _dnsChallengeStore.SetTxtRecord(
            forwardedTxtRecord,
            dnsValue,
            ttl: 30,
            validFor: TimeSpan.FromMinutes(10));
          try
          {
            await writeLog((hostname, "4", $"Validating challenge..."));
            await acmeClient.ValidateChallengeAsync(dns01Challenge.Url!);
            await writeLog((hostname, "4", $"Waiting for challenge validation..."));
            var validatedChallenge = await acmeClient.WaitForChallengeValidAsync(dns01Challenge.Url!);
            await writeLog((hostname, "4", $"Challenge status: {validatedChallenge.Status}"));
          }
          finally
          {
            _dnsChallengeStore.RemoveRecord(forwardedTxtRecord);
          }
          continue;
        }

        // TLS-ALPN-01 example
        if (tlsAlpn01Challenge != null)
        {
          await writeLog((hostname, "4", $"TLS-ALPN-01 Challenge: not implemented"));
          // TODO: implement when needed
        }
      }


      await writeLog((hostname, "5", $"Waiting for order to become 'ready'..."));
      var readyOrder = await acmeClient.WaitForOrderReadyAsync(acmeOrder.Url!);
      await writeLog((hostname, "5", $"Order status: {readyOrder.Status}"));

      await writeLog((hostname, "6", $"Finalizing order (submitting CSR)..."));
      var (pendingOrder, certPrivateKey) = await acmeClient.FinalizeOrderAsync(readyOrder, hostnames);
      await writeLog((hostname, "6", $"Order status after finalize: {pendingOrder.Status}"));

      await writeLog((hostname, "6", $"Waiting for order to become 'valid'..."));
      var validOrder = await acmeClient.WaitForOrderValidAsync(pendingOrder.Url!);
      await writeLog((hostname, "6", $"Order status: {validOrder.Status}"));

      await writeLog((hostname, "7", $"Downloading certificate..."));
      var preferredRootCertificate = account.PreferredRootCertificate.IsNullOrWhiteSpaceThen(null);
      var pemChain = await acmeClient.DownloadCertificateAsync(validOrder);// TODO: preferredRootCertificate
      await writeLog((hostname, "7", $"Certificate is issued..."));

      var pemKey = certPrivateKey.ToPem();

      // windows bug
      // https://github.com/dotnet/runtime/issues/23749
      // workaround: new X509Certificate2(certificate.Export(X509Certificates.X509ContentType.Pkcs12));
      //var certificate = X509Certificate2.CreateFromPem(pem, pem);

      //var pfx = certificateChain
      //  .ToPfx(privateKey)
      //  .Build(hostnames.First(), _pfxPassword);
      //var certificate = new X509Certificate2(pfx, _pfxPassword);

      // Leaf-certificaat koppelen aan private key
      using var certWithKey = X509Certificate2.CreateFromPem(pemChain, pemKey);

      // Alle CERTIFICATE blocks uit de chain laden
      var chainCerts = new X509Certificate2Collection();
      chainCerts.ImportFromPem(pemChain);

      // PFX-collectie opbouwen: leaf+key eerst, daarna intermediates
      var pfxCerts = new X509Certificate2Collection
      {
        certWithKey
      };

      foreach (var cert in chainCerts)
        if (!string.Equals(cert.Thumbprint, certWithKey.Thumbprint, StringComparison.OrdinalIgnoreCase))
          pfxCerts.Add(cert);

      var pfx = pfxCerts.Export(X509ContentType.Pkcs12, _pfxPassword);

      await writeLog((hostname, "8", $"Saving certificate with serial number: {certWithKey.SerialNumber}"));
      await _provider.Save(_context, pfx, certWithKey, pemChain, pemKey);
    }


    private async Task Update(string[] hostnames, Func<AcmeOrder, LakerfieldAcmeClient, Task> validate)
    {
      //try
      //{
      //  var account = await GetAccount();
      //  var acmeClient = await GetInitializedClient(account);
      //  await acmeClient.LoadAccountAsync(account.AccountUrl, account.Key.FromPem());

      //  var acmeOrder = await acmeClient.CreateOrderAsync(hostnames);

      //  await validate(acmeOrder, acmeClient);

      //  var privateKey = KeyFactory.NewKey(KeyAlgorithm.ES256);

      //  var csr = await order.CreateCsr(privateKey);// auto fill csr with SubjectAlternativeNames from order
      //  csr.AddName($"C={account.CertificateCountryName}, ST={account.CertificateState}, L={account.CertificateLocality}, O={account.CertificateOrganization}, OU={account.CertificateOrganizationUnit}, CN={hostnames[0]}");
      //  var der = csr.Generate();
      //  var finalizedOrder = await order.Finalize(der);
      //  var preferredRootCertificate = account.PreferredRootCertificate.IsNullOrWhiteSpaceThen(null);
      //  var certificateChain = await order.Download(preferredRootCertificate);

      //  // custom lets encrypt chain ivm dual android signing with expired root
      //  string pemChain;
      //  if (account.Type == AcmeAccountTypes.LetsEncrypt || account.Type == AcmeAccountTypes.LetsEncryptStaging)
      //    pemChain = CustomChainToPem(certificateChain);
      //  else
      //    pemChain = certificateChain.ToPem();

      //  var pemKey = privateKey.ToPem();
      //  // windows bug
      //  // https://github.com/dotnet/runtime/issues/23749
      //  // workaround: new X509Certificate2(certificate.Export(X509Certificates.X509ContentType.Pkcs12));
      //  //var certificate = X509Certificate2.CreateFromPem(pem, pem);

      //  var pfx = certificateChain
      //    .ToPfx(privateKey)
      //    .Build(hostnames.First(), _pfxPassword);
      //  var certificate = new X509Certificate2(pfx, _pfxPassword);


      //  await _provider.Save(_context, pfx, certificate, pemChain, pemKey);
      //}
      //catch (Exception e)
      //{
      //  Console.WriteLine(e);
      //  throw;
      //}
    }


    /// <summary>
    /// Account keys written by the previous (Certes based) version are SEC1 "EC PRIVATE KEY" or
    /// PKCS#1 "RSA PRIVATE KEY" PEM blocks; Lakerfield.Acme only reads PKCS#8 "PRIVATE KEY".
    /// Returns true with the re-encoded key when a conversion was needed.
    /// </summary>
    internal static bool TryConvertLegacyKey(string pem, out string pkcs8Pem)
    {
      pkcs8Pem = pem;
      if (string.IsNullOrWhiteSpace(pem) || pem.Contains("-----BEGIN PRIVATE KEY-----"))
        return false;

      if (pem.Contains("-----BEGIN EC PRIVATE KEY-----"))
      {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(pem);
        pkcs8Pem = ecdsa.ExportPkcs8PrivateKeyPem();
        return true;
      }

      if (pem.Contains("-----BEGIN RSA PRIVATE KEY-----"))
      {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(pem);
        pkcs8Pem = rsa.ExportPkcs8PrivateKeyPem();
        return true;
      }

      return false;
    }

    private async Task<AcmeAccount> GetAccount()
    {
      var account = await _provider.GetAccount(_context);

      if (string.IsNullOrWhiteSpace(account.Key))
      {
        var acmeClient = await GetInitializedClient(account);
        var key = acmeClient.GenerateAccountKey();
        var accountResponse = await acmeClient.CreateAccountAsync(account.Mail, termsOfServiceAgreed: true);//TODO: account.TermsOfServiceAgreed
        // TODO: eab: account.EabKeyIdentifier, account.EabKey, account.EabKeyAlgorithm

        // Save the account key for later use
        account.Key = key.ToPem();
        account.AccountUrl = accountResponse.Url;

        await _provider.SetAccount(account, _context);
      }

      return account;
    }

    private Task<LakerfieldAcmeClient> GetInitializedClient(AcmeAccount account)
    {
      if (account.Type == AcmeAccountTypes.Custom)
        return GetInitializedClient(new Uri(account.AcmeDiscoveryUrl));
      return GetInitializedClient(GetServer(account.Type));
    }

    private async Task<LakerfieldAcmeClient> GetInitializedClient(Uri acmeDirectoryUrl)
    {
      var client = new LakerfieldAcmeClient(acmeDirectoryUrl, new HttpClient());
      await client.LoadDirectoryAsync();
      return client;
    }

    private Uri GetServer(AcmeAccountTypes type)
    {
      switch (type)
      {
        case AcmeAccountTypes.LetsEncrypt:
          return WellKnownServers.LetsEncrypt;

        case AcmeAccountTypes.LetsEncryptStaging:
          return WellKnownServers.LetsEncryptStaging;

        case AcmeAccountTypes.ZeroSsl:
          return WellKnownServers.ZeroSsl;

        default:
        case AcmeAccountTypes.Unknown:
          throw new ArgumentOutOfRangeException();
      }
    }

  }
}
