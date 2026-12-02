using System.Windows;

namespace LakerProxy.ProxyPlayground.Views
{
  /// <summary>
  /// Interaction logic for ImportOptionsView.xaml
  /// </summary>
  public partial class ImportOptionsView : Window
  {
    public ImportOptionsView()
    {
      InitializeComponent();
      Loaded += (s, e) => TagsText.Focus();
    }
  }
}
