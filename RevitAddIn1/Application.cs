using Autodesk.Revit.UI;
using Nice3point.Revit.Toolkit.External;
using RevitAddin1.Commands;
using RevitAddIn1.Commands;
using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Imaging;

namespace RevitAddIn1
{
    /// <summary>
    ///     Application entry point
    /// </summary>
    [UsedImplicitly]
    public class Application : ExternalApplication
    {
        public override void OnStartup()
        {
            string baseDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            string[] assembliesToLoad =
            {
                "MaterialDesignThemes.Wpf.dll",
                "MaterialDesignColors.dll",
                "Microsoft.Xaml.Behaviors.dll",
                "ControlzEx.dll"
            };

            foreach (string dll in assembliesToLoad)
            {
                string dllPath = Path.Combine(baseDir, dll);
                if (File.Exists(dllPath))
                {
                    try
                    {
                        Assembly.LoadFrom(dllPath);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"Failed to load {dll}: {ex.Message}");
                    }
                }
                else
                {
                    MessageBox.Show($"Missing DLL: {dllPath}");
                }
            }

            CreateRibbon();
        }

        private void CreateRibbon()
        {
            var panel = Application.CreatePanel("NAGA TOOL", "NAGA BIM");

            // Get the icon paths
            string baseDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            string iconPath = Path.Combine(baseDir, "Resources", "Icons", "p.png");

            // Create the button first (this returns the PushButton)
            var button = panel.AddPushButton<StartupCommand>("Parameter Importer")
                .SetImage("/RevitAddIn1;component/Resources/Icons/p.png")
                .SetLargeImage("/RevitAddIn1;component/Resources/Icons/p.png");

            // Now load and resize icons and set them directly on the button
            var smallIcon = LoadAndResizeImage(iconPath, 16, 16);
            var largeIcon = LoadAndResizeImage(iconPath, 25, 25);

            // Set the resized images directly on the Image property
            if (smallIcon != null)
            {
                button.Image = smallIcon;
            }

            if (largeIcon != null)
            {
                button.LargeImage = largeIcon;
            }
        }

        /// <summary>
        /// Helper to load and resize an image to exact size.
        /// </summary>
        private BitmapSource LoadAndResizeImage(string path, int width, int height)
        {
            if (!File.Exists(path))
            {
                System.Diagnostics.Debug.WriteLine($"Icon file not found: {path}");
                return null;
            }

            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(path, UriKind.Absolute);
                bitmap.DecodePixelWidth = width;
                bitmap.DecodePixelHeight = height;
                bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                bitmap.Freeze();

                return bitmap;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to load icon {path}: {ex.Message}");
                return null;
            }
        }
    }
}