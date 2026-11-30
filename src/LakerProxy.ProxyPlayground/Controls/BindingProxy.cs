using System.Windows;

namespace LakerProxy.ProxyPlayground.Controls
{
  /// <summary>
  /// Carries a DataContext into places outside the visual tree, such as DataGrid columns:
  /// declare it as a resource with Data="{Binding}" and bind to Data.* with Source={StaticResource ...}
  /// </summary>
  public class BindingProxy : Freezable
  {
    public static readonly DependencyProperty DataProperty =
      DependencyProperty.Register(nameof(Data), typeof(object), typeof(BindingProxy), new UIPropertyMetadata(null));

    public object Data
    {
      get { return GetValue(DataProperty); }
      set { SetValue(DataProperty, value); }
    }

    protected override Freezable CreateInstanceCore()
    {
      return new BindingProxy();
    }
  }
}
