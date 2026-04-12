using Microsoft.UI.Xaml.Media.Imaging;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SmartFnKeys
{
    internal class WindowsList
    {
        // Импорт функций из системных библиотек Windows
        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        public static List<WindowInfo> GetOpenWindows()
        {
            List<WindowInfo> windowList = new List<WindowInfo>();

            EnumWindows((hWnd, lParam) =>
            {
                // Проверяем, видимо ли окно
                if (!IsWindowVisible(hWnd))
                {
                    return true;
                }
                    
                // Получаем заголовок окна
                StringBuilder titleBuilder = new StringBuilder(256);
                GetWindowText(hWnd, titleBuilder, 256);
                string title = titleBuilder.ToString();

                if (string.IsNullOrEmpty(title))
                {
                    return true;
                }

                // Получаем ID процесса, чтобы узнать имя .exe
                GetWindowThreadProcessId(hWnd, out uint processId);
                try
                {
                    using (Process proc = Process.GetProcessById((int)processId))
                    {
                        string processName = proc.MainModule?.ModuleName ?? "Unknown"; // Например, chrome.exe
                        string path = proc.MainModule.FileName;

                        windowList.Add(new WindowInfo
                        {
                            ProcessName = proc.MainModule.ModuleName.ToLower(),
                            Title = title,
                            FullPath = proc.MainModule.FileName,
                            IsFnActive = true,
                            AppIcon = GetIcon(path)
                        });
                    }
                }
                catch
                {
                    // Игнорируем процессы, к которым нет доступа (системные)
                }
                               
                return true; // Продолжаем перебор
            }, IntPtr.Zero);

            return windowList;
        }

        private static BitmapImage? GetIcon(string fileName)
        {
            try {
                using (Icon icon = Icon.ExtractAssociatedIcon(fileName))
                {
                    if (icon == null)
                    {
                        return null;
                    }

                    using (Bitmap bitmap = icon.ToBitmap()) {
                        using (MemoryStream ms = new MemoryStream())
                        {
                            bitmap.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                            ms.Position = 0;
                            BitmapImage bitmapImage = new BitmapImage();
                            bitmapImage.SetSource(ms.AsRandomAccessStream());
                            return bitmapImage;
                        } 
                    }
                }
            } catch { return null; }
        }
    }
}
