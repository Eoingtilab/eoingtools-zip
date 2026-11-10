using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace EoingZip.Converters;

/// <summary>
/// 불리언을 WPF 표시 상태로 바꿉니다.
/// 공통 SDK에 없는 변환기이므로 제품 고유 변환기로 등록합니다.
/// </summary>
public sealed class BooleanToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var flag = value is bool b && b;
        if (parameter is string text &&
            text.Equals("invert", StringComparison.OrdinalIgnoreCase))
        {
            flag = !flag;
        }

        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is Visibility visibility && visibility == Visibility.Visible;
}
