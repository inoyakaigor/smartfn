using LenovoLegionToolkit;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;
using WinRT.Interop;

namespace SmartFnKeys
{
    public sealed partial class MainWindow : Window
    {
		// Константы Win32
		private const uint WM_SETICON = 0x0080;
		private const int ICON_SMALL = 0;
		private const int ICON_BIG = 1;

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

		[DllImport("user32.dll", CharSet = CharSet.Auto)]
		private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

		private unsafe void SetTitleBarIcon()
		{
            try { 
        		var hWnd = (HWND)WindowNative.GetWindowHandle(this);
        
        		string mainModulePath = Process.GetCurrentProcess().MainModule.FileName;
        
        		// 3. Извлекаем иконку из ресурсов EXE
        		HICON hIcon;
        		fixed (char* pPath = mainModulePath)
        		{
        			// Передаем PCWSTR (указатель на строку) и пустой HINSTANCE
        			hIcon = PInvoke.ExtractIcon(default, new PCWSTR(pPath), 0);
        		}
        
        		// 4. Проверяем, что иконка успешно извлечена
        		if (hIcon.Value != null) {
				    // В CsWin32 LPARAM принимает nint. Приводим void* -> nint
				    nint iconHandle = (nint)hIcon.Value;
				    // Устанавливаем большую и малую иконки через SendMessage
				    PInvoke.SendMessage(hWnd, PInvoke.WM_SETICON, new WPARAM((nuint)ICON_BIG), new LPARAM(iconHandle));
        			PInvoke.SendMessage(hWnd, PInvoke.WM_SETICON, new WPARAM((nuint)ICON_SMALL), new LPARAM(iconHandle));
        		}
        	} catch (Exception ex) {
                Debug.WriteLine($"Failed to set icon: {ex.Message}");
            }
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
			if (sender is not ToggleSwitch toggleSwitch) return;

			if (toggleSwitch.DataContext is WindowInfo rule)
            {
				if (toggleSwitch.IsOn)
				{
					Debug.WriteLine($"Правило включено для процесса: {rule.ProcessName}");
					rule.IsActive = true;
				}
				else
				{
					Debug.WriteLine($"Правило выключено для процесса: {rule.ProcessName}");
					rule.IsActive = false;
				}
			}

			Settings.SaveSettings(_settings.ToList());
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
                MinWidth=1000,
				XamlRoot = Content.XamlRoot,
				FullSizeDesired = false
			};

			// ХАК: Переопределяем встроенные ограничения размера WinUI 3
			dialog.Resources["ContentDialogMaxWidth"] = 800; // Укажите нужную ширину
			//dialog.Resources["ContentDialogMaxHeight"] = 800;  // Укажите нужную высоту

			var result = await dialog.ShowAsync();

			// Если нажата кнопка "Добавить" и процесс выбран
			if (result == ContentDialogResult.Primary && picker.SelectedProcess != null)
			{
				var newRule = picker.SelectedProcess;
				newRule.IsActive = true;
				newRule.RuleIsActive = true;

				_settings.Add(newRule);

				// Обновляем отображение в главном окне
				RefreshWindows();
			}
		}

        private void RuleStatus_Clicked(object sender, RoutedEventArgs e)
        {
			var checkbox = sender as CheckBox;
			// DataContext содержит твой объект WindowInfo для этой строки
			var rule = checkbox.DataContext as WindowInfo;

			if (rule == null)
            {
                return;
            }

            if (checkbox.IsChecked == true)
            {
                rule.RuleIsActive = true;
            }
            else {
                rule.RuleIsActive = false;
            }

                Debug.WriteLine($"Процесс {rule.ProcessName} теперь имеет статус {checkbox.IsChecked}");

			Settings.SaveSettings(_settings.ToList());
		}
	}
}
