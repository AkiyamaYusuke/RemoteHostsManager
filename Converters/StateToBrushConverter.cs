using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace RemoteHosts
{
    // 状态字符串 -> 颜色（从当前主题资源取，跟随亮/暗色）
    internal sealed class StateToBrushConverter : IValueConverter
    {
        private static readonly Color SuccessColor = Color.FromRgb(22, 163, 74);
        private static readonly Color DangerColor = Color.FromRgb(220, 38, 38);
        private static readonly Color WarningColor = Color.FromRgb(217, 119, 6);
        private static readonly Color MutedColor = Color.FromRgb(100, 116, 139);

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string s = (value as string) ?? "";
            switch (s)
            {
                case "ok":
                case "success":
                    return Get("Success", SuccessColor);
                case "denied":
                case "nokey":
                case "refused":
                case "fail":
                case "danger":
                    return Get("Danger", DangerColor);
                case "nouser":
                case "timeout":
                case "warning":
                    return Get("Warning", WarningColor);
                default:
                    return Get("TextMuted", MutedColor);
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }

        private static Brush Get(string key, Color fallback)
        {
            try
            {
                Brush b = Application.Current == null ? null : Application.Current.TryFindResource(key) as Brush;
                if (b != null) return b;
            }
            catch { }
            return new SolidColorBrush(fallback);
        }
    }
}
