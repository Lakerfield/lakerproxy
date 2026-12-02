using System.Collections.Generic;
using Caliburn.Micro;
using LakerProxy.WebApi.Models;

namespace LakerProxy.ProxyPlayground.ViewModels
{
  /// <summary>
  /// Options asked once before importing website export files: extra tags that are
  /// added to every imported website, e.g. to find them back after a migration.
  /// </summary>
  public class ImportOptionsViewModel : Screen
  {
    public override string DisplayName
    {
      get { return "Import websites"; }
      set { }
    }

    public ImportOptionsViewModel(string target, int fileCount)
    {
      Summary = $"Import {fileCount} file(s) into {target}";
    }

    public string Summary { get; }

    private string _tagsText = "";
    /// <summary>
    /// Space separated words, normalized like the website editor
    /// </summary>
    public string TagsText
    {
      get { return _tagsText; }
      set
      {
        if (Equals(value, _tagsText)) return;
        _tagsText = value ?? "";
        NotifyOfPropertyChange();
      }
    }

    public List<string> Tags
    {
      get { return Website.NormalizeTags(TagsText); }
    }

    public async void Ok()
    {
      await TryCloseAsync(true);
    }

    public async void Cancel()
    {
      await TryCloseAsync(false);
    }
  }
}
