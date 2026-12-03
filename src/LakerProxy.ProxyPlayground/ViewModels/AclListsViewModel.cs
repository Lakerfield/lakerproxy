using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Caliburn.Micro;
using LakerProxy.ProxyPlayground.Settings;
using LakerProxy.WebApi;
using Entity = LakerProxy.WebApi.Models.AclList;
using EntityVm = LakerProxy.ProxyPlayground.ViewModels.AclListViewModel;

namespace LakerProxy.ProxyPlayground.ViewModels
{
  /// <summary>
  /// Named acl lists of the connected proxy; websites reference them in their acl as @name
  /// </summary>
  public class AclListsViewModel : BaseTabViewModel<ProxyServer>
  {
    public override string IconKey => "Icon.Filter";

    public override string DisplayName
    {
      get { return $"Acl lists on {Settings.Omschrijving}"; }
      set { }
    }

    public new ProxyServer Settings => (ProxyServer)base.Settings;

    public LakerProxyApiClient Client { get; private set; }

    public ObservableCollection<EntityVm> Entities { get; private set; }

    private EntityVm _selectedEntity;
    public EntityVm SelectedEntity
    {
      get { return _selectedEntity; }
      set
      {
        if (Equals(value, _selectedEntity)) return;
        _selectedEntity = value;
        NotifyOfPropertyChange();
        NotifyOfPropertyChange(() => CanEdit);
        NotifyOfPropertyChange(() => CanCopy);
        NotifyOfPropertyChange(() => CanDelete);
      }
    }

    public AclListsViewModel(ProxyServer settings) : base(settings)
    {
      Entities = new ObservableCollection<EntityVm>();

      Client = new LakerProxyApiClient(new LakerProxyApiOptions()
      {
        ApiBaseUrl = settings.Url,
        ApiKey = settings.Username + settings.Password,
      });

      Refresh();
    }


    public async void Refresh()
    {
      FormEnabled = false;
      try
      {
        var entities = await Client.AclListGet();

        Entities.Clear();

        foreach (var entity in entities.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
          Entities.Add(new EntityVm(entity));
      }
      catch (Exception exception)
      {
        App.ShowException(ExceptionTitle, exception);
      }
      finally
      {
        FormEnabled = true;
      }
    }

    private async Task<bool> EditInWindow(EntityVm entityVm)
    {
      var windowManager = IoC.Get<IWindowManager>();
      return await windowManager.ShowDialogAsync(entityVm) == true;
    }


    public async void New()
    {
      var entity = new EntityVm(new Entity());
      if (!await EditInWindow(entity))
        return;

      FormEnabled = false;
      try
      {
        await Client.AclListPost(entity.Entity);
      }
      catch (Exception exception)
      {
        App.ShowException("Create failed", exception);
      }
      FormEnabled = true;
      Refresh();
    }



    public async void Edit(EntityVm entityVm = null)
    {
      entityVm = entityVm ?? SelectedEntity;
      if (entityVm == null)
        return;

      var copy = entityVm.Clone();
      if (!await EditInWindow(copy))
        return;

      FormEnabled = false;
      try
      {
        await Client.AclListPut(copy.Entity);
      }
      catch (Exception exception)
      {
        App.ShowException("Update failed", exception);
      }
      FormEnabled = true;
      Refresh();
    }

    public bool CanEdit
    {
      get { return SelectedEntity != null; }
    }



    public async void Copy()
    {
      var original = SelectedEntity;
      if (original == null)
        return;

      var copy = original.Clone();
      copy.Entity.Id = "";
      copy.Entity.Name = "";
      copy.Entity.UsedBy.Clear();
      if (!await EditInWindow(copy))
        return;

      FormEnabled = false;
      try
      {
        await Client.AclListPost(copy.Entity);
      }
      catch (Exception exception)
      {
        App.ShowException("Create failed", exception);
      }
      FormEnabled = true;
      Refresh();
    }

    public bool CanCopy
    {
      get { return SelectedEntity != null; }
    }



    public async void Delete()
    {
      var entity = SelectedEntity;
      if (entity == null)
        return;

      // the server refuses as well, but say it up front with the hostnames
      if (entity.Entity.UsedBy.Count > 0)
      {
        MessageBox.Show(
          $"Acl list '{entity.Entity.Name}' is used by {entity.Entity.UsedBy.Count} website(s) and cannot be deleted:{Environment.NewLine}{string.Join(Environment.NewLine, entity.Entity.UsedBy)}",
          "Delete acl list", MessageBoxButton.OK, MessageBoxImage.Warning);
        return;
      }

      if (MessageBox.Show($"Delete acl list '{entity.Entity.Name}' with {entity.Entity.Entries.Count} entries?", "Delete acl list", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        return;

      FormEnabled = false;
      try
      {
        await Client.AclListDelete(entity.Entity.Id);
        Entities.Remove(entity);
      }
      catch (Exception exception)
      {
        App.ShowException("Delete failed", exception);
      }
      FormEnabled = true;
      Refresh();
    }

    public bool CanDelete
    {
      get { return SelectedEntity != null; }
    }

  }
}
