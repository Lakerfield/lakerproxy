using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Caliburn.Micro;
using LakerProxy.ProxyPlayground.Settings;
using LakerProxy.WebApi;
using LakerProxy.WebApi.Models;
using Entity = LakerProxy.WebApi.Models.ScanRule;
using EntityVm = LakerProxy.ProxyPlayground.ViewModels.ScanRuleViewModel;

namespace LakerProxy.ProxyPlayground.ViewModels
{
  /// <summary>
  /// The scan rules of the connected proxy and the limits at which a scanning address is
  /// blocked; both are shared by all servers on the same database
  /// </summary>
  public class ScanRulesViewModel : BaseTabViewModel<ProxyServer>
  {
    public override string IconKey => "Icon.Target";

    public override string DisplayName
    {
      get { return $"Scan rules on {Settings.Omschrijving}"; }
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

    private int _threshold = 100;
    /// <summary>The score an address has to reach to be blocked</summary>
    public int Threshold
    {
      get { return _threshold; }
      set
      {
        if (value == _threshold) return;
        _threshold = value;
        NotifyOfPropertyChange();
      }
    }

    private int _windowSeconds = 300;
    /// <summary>Within this many seconds, counted from the first hit of the address</summary>
    public int WindowSeconds
    {
      get { return _windowSeconds; }
      set
      {
        if (value == _windowSeconds) return;
        _windowSeconds = value;
        NotifyOfPropertyChange();
      }
    }

    private int _blockMinutes = 1440;
    /// <summary>How long the address is blocked then</summary>
    public int BlockMinutes
    {
      get { return _blockMinutes; }
      set
      {
        if (value == _blockMinutes) return;
        _blockMinutes = value;
        NotifyOfPropertyChange();
      }
    }

    public ScanRulesViewModel(ProxyServer settings) : base(settings)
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
        var entities = await Client.ScanRuleGet();

        Entities.Clear();

        foreach (var entity in entities.OrderBy(e => e.Code, StringComparer.OrdinalIgnoreCase))
          Entities.Add(new EntityVm(entity));

        var scanSettings = await Client.ScanSettingsGet();
        Threshold = scanSettings.Threshold;
        WindowSeconds = scanSettings.WindowSeconds;
        BlockMinutes = scanSettings.BlockMinutes;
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

    /// <summary>
    /// Stores the limits; every server follows within a second
    /// </summary>
    public async void SaveSettings()
    {
      FormEnabled = false;
      try
      {
        var saved = await Client.ScanSettingsPut(new ScanSettings()
        {
          Threshold = Threshold,
          WindowSeconds = WindowSeconds,
          BlockMinutes = BlockMinutes,
        });
        Threshold = saved.Threshold;
        WindowSeconds = saved.WindowSeconds;
        BlockMinutes = saved.BlockMinutes;
      }
      catch (Exception exception)
      {
        App.ShowException("Saving the scan settings failed", exception);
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


    private Task<Entity> EditAndSave(EntityVm entityVm, Func<Entity, Task<Entity>> save, string failedTitle)
    {
      return EditAndSave(entityVm, EditInWindow, vm => save(vm.Entity), vm => vm.Clone(), failedTitle);
    }

    public async void New()
    {
      if (await EditAndSave(new EntityVm(new Entity() { Score = 10 }), Client.ScanRulePost, "Create failed") == null)
        return;
      Refresh();
    }



    public async void Edit(EntityVm entityVm = null)
    {
      entityVm = entityVm ?? SelectedEntity;
      if (entityVm == null)
        return;

      if (await EditAndSave(entityVm.Clone(), Client.ScanRulePut, "Update failed") == null)
        return;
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
      copy.Entity.Code = "";
      copy.Entity.SkippedBy.Clear();
      if (await EditAndSave(copy, Client.ScanRulePost, "Create failed") == null)
        return;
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

      if (MessageBox.Show($"Delete scan rule '{entity.Entity.Code}'?", "Delete scan rule", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        return;

      FormEnabled = false;
      try
      {
        await Client.ScanRuleDelete(entity.Entity.Id);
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
