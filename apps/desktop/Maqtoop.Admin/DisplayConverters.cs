using System.Globalization;
using System.Windows.Data;

namespace Maqtoop.Admin;

public sealed class AdminStateLabelConverter : IValueConverter
{
 public object Convert(object value,Type targetType,object parameter,CultureInfo culture)=>AdminViewModel.StateLabel(value?.ToString()??"");
 public object ConvertBack(object value,Type targetType,object parameter,CultureInfo culture)=>Binding.DoNothing;
}

public sealed class FieldCardWidthConverter : IValueConverter
{
 public object Convert(object value,Type targetType,object parameter,CultureInfo culture)=>value is double width && double.IsFinite(width) ? Math.Max(180,(width-20)/2) : 220d;
 public object ConvertBack(object value,Type targetType,object parameter,CultureInfo culture)=>Binding.DoNothing;
}
