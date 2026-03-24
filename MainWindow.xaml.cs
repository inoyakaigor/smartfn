using LenovoLegionToolkit;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using WinRT.Interop;
using System.IO;

namespace SmartFnKeys
{
    public sealed partial class MainWindow : Window
    {
        private readonly FnLockFeature _fnLock = new();
        private DispatcherTimer _focusTimer;
        private string _previousFocusedWindow = string.Empty;
        List<WindowInfo> _windowFnStatuses = new List<WindowInfo>();
		//List<WindowInfo> _settings = new List<WindowInfo>();
		ObservableCollection<WindowInfo> _settings = new ObservableCollection<WindowInfo>();

		public MainWindow()
        {
            InitializeComponent();
			SetTitleBarIcon();
			RefreshWindows();
            LoadSettings();
            //Activated += MainWindow_Activated;

            // Инициализируем таймер
            _focusTimer = new DispatcherTimer();
            _focusTimer.Interval = TimeSpan.FromMilliseconds(50); // Проверка каждые 0.5 сек
            _focusTimer.Tick += FocusTimer_Tick;
            _focusTimer.Start();
            Closed += (s, e) =>
            {
                _focusTimer?.Stop();
            };
        }

		private void SetTitleBarIcon()
		{
			// Получаем дескриптор окна (hWnd)
			IntPtr hWnd = WindowNative.GetWindowHandle(this);

			// Получаем ID окна
			WindowId windowId = Win32Interop.GetWindowIdFromWindow(hWnd);

			// Получаем объект AppWindow
			AppWindow appWindow = AppWindow.GetFromWindowId(windowId);

			// Устанавливаем иконку (путь должен вести к файлу в выходной папке)
			// "Assets\app.ico" — это относительный путь в вашей папке сборки
			appWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets/app.ico"));
		}

		private async void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
        {
            // Отписываемся, чтобы код сработал только один раз при запуске
            Activated -= MainWindow_Activated;

            LoadCurrentState();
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

        private async void LoadCurrentState()
        {
            // Проверка: если дескриптор окна уже равен 0 (IntPtr.Zero), выходим
            var hWnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            if (hWnd == IntPtr.Zero) {
                return;
            }

            try
            {
                var state = await _fnLock.GetStateAsync();
                Title = $"Smart Fn Keys | Status: {state}";
            }
            catch (Exception ex)
            {
                // Не логируем ошибку, если окно закрывается в процессе выполнения catch
                if (WinRT.Interop.WindowNative.GetWindowHandle(this) != IntPtr.Zero)
                {
                    return;
                }

                Title = $"Smart Fn Keys | Error: {ex.Message}";
            }
        }

        public void RefreshWindows(object? sender = null, RoutedEventArgs? e = null)
        {
			//var windows = WindowsList.GetOpenWindows();
			//string formattedJson = JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true });
			//Debug.WriteLine(formattedJson);
   //         Debug.WriteLine($"ДЛИНА ЛИСТА {_settings.Count}");
            WindowsListView.ItemsSource = _settings;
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
            
            //StatusRun.Text = $"Focus: {title}";
            
            if (_previousFocusedWindow != title)
            {
                _previousFocusedWindow = title;
                //RefreshWindows();
            }

            LoadCurrentState();
        }

        public void WindowsListView_ToggleChanged(object sender, RoutedEventArgs e)
        {
            return;
        }

        private async void LoadSettings() {
            var savedSettings = await Settings.LoadSettings();
            _settings = new ObservableCollection<WindowInfo>(savedSettings ?? new List<WindowInfo>());
            WindowsListView.ItemsSource = _settings;
        }


		private async void AddRule(object sender, RoutedEventArgs e)
		{
			// Создаем экземпляр нашего списка процессов
			var picker = new ProcessPickerContent();

			// Создаем диалоговое окно
			ContentDialog dialog = new ContentDialog
			{
				Title = "Add new rule",
				Content = picker,
				PrimaryButtonText = "Add new rule",
				CloseButtonText = "Cancel",
				XamlRoot = Content.XamlRoot // Важно для WinUI 3
			};

			var result = await dialog.ShowAsync();

			// Если нажата кнопка "Добавить" и процесс выбран
			if (result == ContentDialogResult.Primary && picker.SelectedProcess != null)
			{
				var newRule = picker.SelectedProcess;
				newRule.IsActive = true;

				_settings.Add(newRule);

				// Обновляем отображение в главном окне
				RefreshWindows();
			}
		}
	}
}
