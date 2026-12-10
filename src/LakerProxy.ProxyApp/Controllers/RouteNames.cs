namespace LakerProxy.ProxyApp.Controllers
{
  public static class RouteNames
  {
    public const string ApiUserGet = nameof(ApiUserGet);
    public const string ApiUserGetById = nameof(ApiUserGetById);
    public const string ApiUserPost = nameof(ApiUserPost);
    public const string ApiUserPutById = nameof(ApiUserPutById);
    public const string ApiUserDelete = nameof(ApiUserDelete);

    public const string CertificateGetByName = nameof(CertificateGetByName);

    public const string ServerGet = nameof(ServerGet);
    public const string ServerGetById = nameof(ServerGetById);
    public const string ServerPost = nameof(ServerPost);
    public const string ServerPutById = nameof(ServerPutById);

    public const string LogGet = nameof(LogGet);
    public const string LogStream = nameof(LogStream);

    public const string AcmeLogGet = nameof(AcmeLogGet);
    public const string AcmeLogStream = nameof(AcmeLogStream);

    public const string AclListGet = nameof(AclListGet);
    public const string AclListGetById = nameof(AclListGetById);
    public const string AclListPost = nameof(AclListPost);
    public const string AclListPutById = nameof(AclListPutById);
    public const string AclListDelete = nameof(AclListDelete);

    public const string ScanRuleGet = nameof(ScanRuleGet);
    public const string ScanRuleGetById = nameof(ScanRuleGetById);
    public const string ScanRulePost = nameof(ScanRulePost);
    public const string ScanRulePutById = nameof(ScanRulePutById);
    public const string ScanRuleDelete = nameof(ScanRuleDelete);
    public const string ScanSettingsGet = nameof(ScanSettingsGet);
    public const string ScanSettingsPut = nameof(ScanSettingsPut);

    public const string AcmeAccountGet = nameof(AcmeAccountGet);
    public const string AcmeAccountGetById = nameof(AcmeAccountGetById);
    public const string AcmeAccountPost = nameof(AcmeAccountPost);
    public const string AcmeAccountPutById = nameof(AcmeAccountPutById);

    public const string WebsiteGet = nameof(WebsiteGet);
    public const string WebsiteGetById = nameof(WebsiteGetById);
    public const string WebsiteCertificateGetById = nameof(WebsiteCertificateGetById);
    public const string WebsiteCertificatePost = nameof(WebsiteCertificatePost);
    public const string WebsitePost = nameof(WebsitePost);
    public const string WebsiteUploadWebsiteData = nameof(WebsiteUploadWebsiteData);
    public const string WebsiteDownloadWebsiteData = nameof(WebsiteDownloadWebsiteData);
    public const string WebsiteDeleteWebsiteData = nameof(WebsiteDeleteWebsiteData);
    public const string WebsitePutById = nameof(WebsitePutById);
    public const string WebsiteDelete = nameof(WebsiteDelete);

    public const string TrafficGet = nameof(TrafficGet);
    public const string TrafficStreamRequests = nameof(TrafficStreamRequests);
    public const string TrafficGetBlocks = nameof(TrafficGetBlocks);
    public const string TrafficBlock = nameof(TrafficBlock);
    public const string TrafficUnblock = nameof(TrafficUnblock);

    public const string Obsolete = nameof(Obsolete);
  }
}
