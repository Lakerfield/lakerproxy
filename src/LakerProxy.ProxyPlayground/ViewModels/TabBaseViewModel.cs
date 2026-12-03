using System;
using System.Threading.Tasks;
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

    /// <summary>
    /// Shows an editor until the save succeeds or the user cancels. A failed save (e.g. a server
    /// validation error) shows the message and reopens the editor with the edits kept, so nothing
    /// typed is lost. A closed dialog screen is not shown again, hence the clone for the retry.
    /// Returns the saved entity, or null when cancelled.
    /// </summary>
    protected async Task<TResult> EditAndSave<TVm, TResult>(
      TVm editor,
      Func<TVm, Task<bool>> showEditor,
      Func<TVm, Task<TResult>> save,
      Func<TVm, TVm> clone,
      string failedTitle)
      where TResult : class
    {
      while (await showEditor(editor))
      {
        FormEnabled = false;
        try
        {
          return await save(editor);
        }
        catch (Exception exception)
        {
          App.ShowException(failedTitle, exception);
        }
        finally
        {
          FormEnabled = true;
        }
        editor = clone(editor);
      }
      return null;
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
