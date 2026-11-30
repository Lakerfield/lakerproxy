using Caliburn.Micro;
using LakerProxy.ProxyPlayground.Settings;

namespace LakerProxy.ProxyPlayground.ViewModels
{
  public class TabBaseViewModel : Screen
  {
    /// <summary>
    /// Resource key of the Geometry (Resources/Icons.xaml) shown in the tab header,
    /// the same icon as the toolbar button that opens the tab. Null = no icon.
    /// </summary>
    public virtual string IconKey => null;

    private bool _formEnabled = true;
    public bool FormEnabled
    {
      get { return _formEnabled; }
      set
      {
        _formEnabled = value;
        NotifyOfPropertyChange(() => FormEnabled);
      }
    }

    
  }

  public class BaseTabViewModel<T> : TabBaseViewModel where T : EtradeBase<T>
  {
    public EtradeBase<T> Settings { get; set; }
    public string ExceptionTitle => $"Fout in [{Settings.Omschrijving}] connectie";

    public override string DisplayName
    {
      get
      {
        return Settings.Omschrijving;
      }
      set
      {
        base.DisplayName = value;
      }
    }

    public BaseTabViewModel(EtradeBase<T> settings)
    {
      Settings = settings;
    }


  }
}
