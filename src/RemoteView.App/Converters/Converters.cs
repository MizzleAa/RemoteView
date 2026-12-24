using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace RemoteView.App.Converters;

/// <summary>True when the value equals the parameter (radio buttons bound to an enum). Back: true → parameter.</summary>
[ValueConversion(typeof(object), typeof(bool))]
public sealed class EqualsToBooleanConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => Equals(value, parameter);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? parameter : Binding.DoNothing;
}

/// <summary>Visible when the value equals the parameter (one panel per section), otherwise Collapsed.</summary>
[ValueConversion(typeof(object), typeof(Visibility))]
public sealed class EqualsToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Equals(value, parameter) ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// Visible for true (or, with parameter "Invert", for false). Parameter "Hidden" hides with
/// <see cref="Visibility.Hidden"/> instead of Collapsed (the element keeps its size: the RDP host).
/// </summary>
[ValueConversion(typeof(bool), typeof(Visibility))]
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var visible = value is true;
        if (parameter is "Invert")
        {
            visible = !visible;
        }

        return visible ? Visibility.Visible : parameter is "Hidden" ? Visibility.Hidden : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Visible when the value is a non-empty string (or any non-null object).</summary>
[ValueConversion(typeof(object), typeof(Visibility))]
public sealed class NotEmptyToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is null || (value is string text && text.Length == 0) ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// Left padding of a tree row from its depth (so selection and hover fill the whole row width).
/// The parameter is the indent per level; the value is the <see cref="TreeViewItem"/>.
/// </summary>
[ValueConversion(typeof(TreeViewItem), typeof(Thickness))]
public sealed class TreeIndentConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var indent = parameter switch
        {
            double d => d,
            string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => 0d,
        };
        var depth = 0;
        if (value is TreeViewItem item)
        {
            for (var owner = ItemsControl.ItemsControlFromItemContainer(item); owner is TreeViewItem parent; owner = ItemsControl.ItemsControlFromItemContainer(parent))
            {
                depth++;
            }
        }

        return new Thickness(depth * indent, 0, 0, 0);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
