using System;
using System.Linq;
using Caliburn.Micro;
using LakerProxy.WebApi;
using Entity = LakerProxy.WebApi.Models.AclList;

namespace LakerProxy.ProxyPlayground.ViewModels
{
  public class AclListViewModel : Screen
  {
    public override string DisplayName
    {
      get { return typeof(Entity).Name; }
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
        NotifyOfPropertyChange(() => Label);
        NotifyOfPropertyChange(() => UsedByText);
        NotifyOfPropertyChange(() => CanOk);
      }
    }

    public AclListViewModel(Entity entity)
    {
      Entity = entity;
    }

    public AclListViewModel Clone()
    {
      return new AclListViewModel(Entity.Clone());
    }

    /// <summary>
    /// The name as the websites refer to it, e.g. @kantoor
    /// </summary>
    public string Label
    {
      get { return string.IsNullOrWhiteSpace(Entity?.Name) ? "" : AclLabel.Format(Entity.Name); }
    }

    public string Name
    {
      get { return Entity.Name; }
      set
      {
        Entity.Name = AclLabel.NormalizeName(value);
        NotifyOfPropertyChange();
        NotifyOfPropertyChange(() => Label);
        NotifyOfPropertyChange(() => CanOk);
      }
    }

    public string UsedByText
    {
      get { return string.Join(Environment.NewLine, Entity.UsedBy); }
    }

    public int UsedByCount
    {
      get { return Entity.UsedBy.Count; }
    }

    public async void Ok()
    {
      if (!CanOk)
        return;
      await TryCloseAsync(true);
    }

    public bool CanOk
    {
      get { return AclLabel.IsValidName(AclLabel.NormalizeName(Entity?.Name)); }
    }

    public async void Cancel()
    {
      await TryCloseAsync(false);
    }

  }
}
