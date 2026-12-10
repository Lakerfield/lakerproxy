using Lakerfield;
using Lakerfield.Bson;
using LakerProxy.Models;
using MongoDB.Bson.Serialization;

namespace LakerProxy.Bson
{
  public class AppBsonConfiguration : ABsonConfig
  {
    public override BsonPriority Priority => BsonPriority.Application1;

    public override void RegisterSerializers()
    {
      //BsonSerializer.RegisterSerializer(typeof(DateTime), new DateTimeSerializer(DateTimeKind.Local));

    }

    public override void RegisterTypes()
    {
      BsonClassMap.RegisterClassMap<Log>(cm =>
      {
        AutoMapAndShortGuidId(cm);

        cm.GetMemberMap(c => c.Owner).SetElementName("o").SetDefaultValue(ShortGuid.Empty).SetIgnoreIfDefault(true);
        cm.GetMemberMap(c => c.Date).SetElementName("d");
        cm.GetMemberMap(c => c.Machine).SetElementName("m");
        cm.GetMemberMap(c => c.ProcessId).SetElementName("p");
        cm.GetMemberMap(c => c.Application).SetElementName("a");
        cm.GetMemberMap(c => c.LogLevel).SetElementName("l");
        //cm.GetMemberMap(c => c.Values);
      });

      BsonClassMap.RegisterClassMap<AclList>(AutoMapAndShortGuidId);
      BsonClassMap.RegisterClassMap<AcmeAccount>(cm =>
      {
        AutoMapAndShortGuidId(cm);

        cm.GetMemberMap(c => c.Default)
          .SetDefaultValue(false)
          .SetIgnoreIfDefault(true);
      });
      BsonClassMap.RegisterClassMap<AcmeLog>(AutoMapAndShortGuidId);
      BsonClassMap.RegisterClassMap<ApiUser>(AutoMapAndShortGuidId);
      BsonClassMap.RegisterClassMap<IpBlock>(AutoMapAndShortGuidId);
      BsonClassMap.RegisterClassMap<ScanRule>(AutoMapAndShortGuidId);
      BsonClassMap.RegisterClassMap<ScanSettings>(AutoMapAndShortGuidId);
      BsonClassMap.RegisterClassMap<Server>(cm =>
      {
        AutoMapAndShortGuidId(cm);
        // a field added by a newer server must not stop an older one from reading the document
        cm.SetIgnoreExtraElements(true);

        // only written when used: servers that do not know the field yet keep reading the document
        cm.GetMemberMap(c => c.AllowAcl)
          .SetShouldSerializeMethod(o => ((Server)o).AllowAcl.Count > 0);
      });
      BsonClassMap.RegisterClassMap<Website>(cm =>
      {
        AutoMapAndShortGuidId(cm);
        // older documents still carry the removed AcmeChallengeLabel field (it is now derived
        // in the api from hostname and server zone); drop it on the next save instead of failing
        cm.SetIgnoreExtraElements(true);

        cm.GetMemberMap(c => c.MaxRequestBodySize)
          .SetDefaultValue(0L);
        cm.GetMemberMap(c => c.MaxWebsiteDataSize)
          .SetDefaultValue(0L);
        // only written when the website opted out of a scan rule
        cm.GetMemberMap(c => c.ScanRulesSkipped)
          .SetShouldSerializeMethod(o => ((Website)o).ScanRulesSkipped.Count > 0);
      });
      BsonClassMap.RegisterClassMap<WebsiteData>(AutoMapAndShortGuidId);
    }

  }
}
