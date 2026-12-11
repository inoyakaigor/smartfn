using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.Foundation;
using Windows.Foundation.Collections;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace SmartFnKeys
{
    /// <summary>
    /// Provides application-specific behavior to supplement the default Application class.
    /// </summary>
    public partial class App : Application
    {
        private Window? _window;

        /// <summary>
        /// Initializes the singleton application object.  This is the first line of authored code
        /// executed, and as such is the logical equivalent of main() or WinMain().
        /// </summary>
        public App()
        {
            InitializeComponent();

            // Последний рубеж: приложение живёт в трее часами, и необработанное исключение
            // в любом обработчике события убило бы его молча, без следа для пользователя.
            UnhandledException += (s, e) => {
                e.Handled = true;
                Debug.WriteLine($"Необработанное исключение: {e.Exception}");
                ReportCrash(e.Exception);
            };
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern int MessageBox(IntPtr hWnd, string text, string caption, uint type);

        /// <summary>
        /// На машине пользователя нет ни отладчика, ни консоли: без этого приложение просто
        /// исчезает, и причину не узнать ни нам, ни ему.
        /// </summary>
        private static void ReportCrash(Exception exception)
        {
            var text = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {exception}\n\n";
            var path = System.IO.Path.Combine(AppPaths.DataDirectory, "crash.log");

            try
            {
                Directory.CreateDirectory(AppPaths.DataDirectory);
                File.AppendAllText(path, text);
            }
            catch (Exception writeFailure)
            {
                Debug.WriteLine($"Не удалось записать crash.log: {writeFailure.Message}");
            }

            // 0x10 = MB_ICONERROR. Диалог вместо тихой смерти: пользователь должен понять,
            // что приложение упало, и знать, какой файл прислать.
            MessageBox(IntPtr.Zero,
                $"Smart Fn Keys hit an unexpected error.\n\n{exception.GetType().Name}: {exception.Message}\n\nDetails: {path}",
                "Smart Fn Keys", 0x10);
        }

        /// <summary>
        /// Invoked when the application is launched.
        /// </summary>
        /// <param name="args">Details about the launch request and process.</param>
        protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
        {
            // Повторный запуск не открывает второе окно, а показывает уже работающее:
            // приложение живёт в трее, и клик по ярлыку из меню «Пуск» выглядит для
            // пользователя именно как просьба открыть окно.
            if (!SingleInstance.TryClaim(ActivateRunningWindow))
            {
                Exit();
                return;
            }

            _window = new MainWindow();
            _window.Activate();
        }

        /// <summary>
        /// Сигнал приходит в фоновом потоке, а окно принадлежит потоку UI.
        /// </summary>
        private void ActivateRunningWindow()
        {
            _window?.DispatcherQueue.TryEnqueue(() => _window.Activate());
        }
    }
}
