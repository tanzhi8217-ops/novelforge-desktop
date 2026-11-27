using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;

namespace NovelForge {
    internal static class Theme {
        public static void EnsureResources() {
            var resources = Application.Current.Resources;
            if (resources.Contains("AppBackground")) return;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("DarkTheme.xaml")) {
                resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(stream));
            }
        }

        public static Brush Brush(string name) {
            return (Brush)Application.Current.FindResource(name);
        }

        public static void Apply(Window window) {
            EnsureResources();
            window.SetResourceReference(Window.BackgroundProperty, "AppBackground");
            window.SetResourceReference(Window.ForegroundProperty, "TextBrush");
            window.SourceInitialized += (sender, args) => {
                IntPtr handle = new WindowInteropHelper(window).Handle;
                int dark = 1;
                // Windows uses attribute 20, with 19 for earlier Windows 10 builds.
                try {
                    if (DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int)) != 0)
                        DwmSetWindowAttribute(handle, 19, ref dark, sizeof(int));
                } catch (DllNotFoundException) {
                } catch (EntryPointNotFoundException) {
                }
            };
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    }
}
