using System;
using System.Linq;
using Caliburn.Micro;
using LakerProxy.WebApi;
using Entity = LakerProxy.WebApi.Models.ScanRule;

namespace LakerProxy.ProxyPlayground.ViewModels
{
  public class ScanRuleViewModel : Screen
  {
    public override string DisplayName
    {
      get { return "Scan rule"; }
      set { }
    }

    private Entity _entity;
    public Entity Entity
    {
      get { return _entity; }
      set
      {
        _entity = value;
        NotifyOfPropertyChange();
        NotifyOfPropertyChange(() => Code);
        NotifyOfPropertyChange(() => SkippedByText);
        NotifyOfPropertyChange(() => CanOk);
      }
    }

    public ScanRuleViewModel(Entity entity)
    {
      Entity = entity;
    }

    public ScanRuleViewModel Clone()
    {
      return new ScanRuleViewModel(Entity.Clone());
    }

    /// <summary>
    /// The word a website opts out of the rule with, and what a block shows as its cause
    /// </summary>
    public string Code
    {
      get { return Entity.Code; }
      set
      {
        Entity.Code = AclLabel.NormalizeName(value);
        NotifyOfPropertyChange();
        NotifyOfPropertyChange(() => CanOk);
      }
    }

    /// <summary>Grid column: the patterns on one line</summary>
    public string PatternsText
    {
      get { return string.Join("  ", Entity.Patterns); }
    }

    /// <summary>Grid column: what a block by this rule lasts</summary>
    public string BlockText
    {
      get { return Entity.BlockPermanently ? "permanent" : ""; }
    }

    public string SkippedByText
    {
      get { return string.Join(Environment.NewLine, Entity.SkippedBy); }
    }

    public int SkippedByCount
    {
      get { return Entity.SkippedBy.Count; }
    }

    public async void Ok()
    {
      if (!CanOk)
        return;
      await TryCloseAsync(true);
    }

    public bool CanOk
    {
      get { return AclLabel.IsValidName(AclLabel.NormalizeName(Entity?.Code)); }
    }

    public async void Cancel()
    {
      await TryCloseAsync(false);
    }

  }
}
