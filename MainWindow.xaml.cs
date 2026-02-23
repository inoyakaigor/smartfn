using LenovoLegionToolkit;
using Microsoft.UI.Xaml;
using System;
using System.Text;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace SmartFnKeys
{
    /// <summary>
    /// An empty window that can be used on its own or navigated to within a Frame.
    /// </summary>
    public sealed partial class MainWindow : Window
    {
        private readonly FnLockFeature _fnLock = new();
        private DispatcherTimer _focusTimer;
        private string _previousFocusedWindow = string.Empty;

        public MainWindow()
        {
            InitializeComponent();
            RefreshWindows();
            this.Activated += MainWindow_Activated;

            // Инициализируем таймер
            _focusTimer = new DispatcherTimer();
            _focusTimer.Interval = TimeSpan.FromMilliseconds(50); // Проверка каждые 0.5 сек
            _focusTimer.Tick += FocusTimer_Tick;
            _focusTimer.Start();
        }

        private async void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
        {
            // Отписываемся, чтобы код сработал только один раз при запуске
            this.Activated -= MainWindow_Activated;

            LoadInitialState();
            RefreshWindows(); // Не забываем загрузить наш список процессов
        }

        public async void SwitchFnStatus_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                //SwitchFnStatus.IsEnabled = false;

                await _fnLock.ToggleAsync();

                var state = await _fnLock.GetStateAsync();

                Title = $"Current status: {state}";
            }
            catch (Exception ex)
            {
                Title = $"Error: {ex.Message}";
            }
            finally
            {
                
               //SwitchFnStatus.IsEnabled = true;
            }
        }

        private async void LoadInitialState()
        {
            try
            {
                var state = await _fnLock.GetStateAsync();
                this.Title = $"Smart Fn Keys | Status: {state}";
            }
            catch (Exception ex)
            {
                this.Title = $"Smart Fn Keys | Error: {ex.Message}";
            }
        }

        private void RefreshWindows()
        {
            var windows = WindowsList.GetOpenWindows();
            WindowsListView.ItemsSource = windows;
        }

        private void FocusTimer_Tick(object sender, object e)
        {
            // 1. Получаем дескриптор активного окна
            IntPtr activeHWnd = WindowsList.GetForegroundWindow();

            // 2. Используем уже имеющийся метод GetWindowText для получения заголовка
            StringBuilder titleBuilder = new StringBuilder(256);
            // Нам нужно сделать GetWindowText публичным в WindowsList или переиспользовать логику
            WindowsList.GetWindowText(activeHWnd, titleBuilder, 256);

            string title = titleBuilder.ToString();

            if (string.IsNullOrEmpty(title))
            {
                return;
            }
            
            StatusRun.Text = $"Focus: {title}";
            
            if (_previousFocusedWindow != title)
            {
                _previousFocusedWindow = title;
                RefreshWindows();
            }
        }
    }
}
