using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;

namespace SSTrack
{
    internal static class ViewLoader
    {
        /// <summary>Loads a loose XAML view that was embedded as a manifest resource.</summary>
        public static FrameworkElement Load(string manifestResourceName)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream stream = asm.GetManifestResourceStream(manifestResourceName))
            {
                if (stream == null)
                    throw new InvalidOperationException("Missing embedded view: " + manifestResourceName);
                using (StreamReader reader = new StreamReader(stream))
                {
                    string xaml = reader.ReadToEnd();
                    object obj = XamlReader.Parse(xaml);
                    FrameworkElement fe = obj as FrameworkElement;
                    if (fe == null) throw new InvalidOperationException("View root is not a FrameworkElement: " + manifestResourceName);
                    return fe;
                }
            }
        }

        public static T Find<T>(FrameworkElement root, string name) where T : class
        {
            object obj = root.FindName(name);
            T typed = obj as T;
            if (typed == null)
                throw new InvalidOperationException("Missing named element '" + name + "' in view.");
            return typed;
        }

        public static SolidColorBrush Brush(string hex)
        {
            Color color = (Color)ColorConverter.ConvertFromString(hex);
            SolidColorBrush brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
    }
}
