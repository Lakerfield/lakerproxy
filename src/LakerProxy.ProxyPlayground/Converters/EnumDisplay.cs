using System;
using System.ComponentModel.DataAnnotations;
using System.Reflection;

namespace LakerProxy.ProxyPlayground.Converters
{
  /// <summary>
  /// Display text of an enum member: its [Display(Name)] when present, otherwise the humanized member name
  /// </summary>
  public static class EnumDisplay
  {
    public static DisplayAttribute GetAttribute(Enum value)
    {
      return value.GetType().GetField(value.ToString())?.GetCustomAttribute<DisplayAttribute>();
    }

    public static string GetName(Enum value)
    {
      var name = GetAttribute(value)?.GetName();
      if (!string.IsNullOrWhiteSpace(name))
        return name;
      return HumanizeConverter.Humanize(value.ToString());
    }
  }
}
