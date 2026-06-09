using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

using LenovoLegionToolkit;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Dispatching;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

using WinRT.Interop;

namespace SmartFnKeys {
	public sealed partial class MainWindow : Window {
		// Константы Win32
		private const uint WM_SETICON = 0x0080;
		private const int ICON_SMALL = 0;
		private const int ICON_BIG = 1;

		private readonly FnLockFeature _fnLock = new();
		private DispatcherTimer _focusTimer;
		private string _previousFocusedWindow = string.Empty;
		private bool _previousFnState = false;
		List<WindowInfo> _windowFnStatuses = new List<WindowInfo>();
		ObservableCollection<WindowInfo> _settings = new ObservableCollection<WindowInfo>();

		public MainWindow() {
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
			Closed += (s, e) => {
				_focusTimer?.Stop();
			};
		}

		[DllImport("user32.dll", CharSet = CharSet.Auto)]
		private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

		private unsafe void SetTitleBarIcon() {
			try {
				var hWnd = (HWND)WindowNative.GetWindowHandle(this);

				string mainModulePath = Process.GetCurrentProcess().MainModule.FileName;

				// 3. Извлекаем иконку из ресурсов EXE
				HICON hIcon;
				fixed (char* pPath = mainModulePath) {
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
				WriteLog($"Failed to set icon: {ex.Message}");
			}
		}

		private async void MainWindow_Activated(object sender, WindowActivatedEventArgs args) {
			// Отписываемся, чтобы код сработал только один раз при запуске
			Activated -= MainWindow_Activated;

			LoadCurrentState();
			RefreshWindows(); // Не забываем загрузить наш список процессов
		}

		public async void SwitchFnStatus_Click(object sender, RoutedEventArgs e) {
			try {
				//SwitchFnStatus.IsEnabled = false;

				await _fnLock.ToggleAsync();

				var state = await _fnLock.GetStateAsync();

				Title = $"Current status: {state}";
			} catch (Exception ex) {
				Title = $"Error: {ex.Message}";
			} finally {

				//SwitchFnStatus.IsEnabled = true;
			}
		}

		private async void LoadCurrentState() {
			if (WinRT.Interop.WindowNative.GetWindowHandle(this) == IntPtr.Zero) {
				return;
			}

			try {
				var state = await _fnLock.GetStateAsync();
				Title = $"Smart Fn Keys | Status: {state}";
			} catch (Exception ex) {
				// Не логируем ошибку, если окно закрывается в процессе выполнения catch
				if (WinRT.Interop.WindowNative.GetWindowHandle(this) != IntPtr.Zero) {
					return;
				}

				Title = $"Smart Fn Keys | Error: {ex.Message}";
			}
		}

		public void RefreshWindows(object? sender = null, RoutedEventArgs? e = null) {
			WindowsListView.ItemsSource = _settings;
		}

		[DllImport("user32.dll")]
		public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

		private async void FocusTimer_Tick(object sender, object e) {
			// 1. Получаем дескриптор активного окна
			IntPtr activeHWnd = WindowsList.GetForegroundWindow();

			// 2. Используем уже имеющийся метод GetWindowText для получения заголовка
			StringBuilder titleBuilder = new StringBuilder(256);
			// Нам нужно сделать GetWindowText публичным в WindowsList или переиспользовать логику
			WindowsList.GetWindowText(activeHWnd, titleBuilder, 256);

			string title = titleBuilder.ToString();

			if (string.IsNullOrEmpty(title)) {
				if (_previousFnState) {
					await _fnLock.Enable();
				} else {
					await _fnLock.Disable();
				}
				return;
			}

			if (_previousFocusedWindow != title) {
				bool currentState = await _fnLock.GetCurrentState();
				WriteLog("\n==========\n");
				WriteLog($"Window changed {_previousFocusedWindow} → {title}; Previous state {currentState}");

				string? processName = null;

				GetWindowThreadProcessId(activeHWnd, out uint processId);

				try {
					using (Process proc = Process.GetProcessById((int)processId)) {
						processName = proc.MainModule?.ModuleName;

						string path = proc.MainModule.FileName;
					}
				} catch {
					// Игнорируем процессы, к которым нет доступа (системные)
				}

				if (string.IsNullOrEmpty(processName)) {
					WriteLog("processName is empty");
					return;
				}

				WriteLog($"Process name is {processName}");
				var rule = _settings.FirstOrDefault(rule => (
					rule.ProcessName == processName.ToLowerInvariant() &&
					(string.IsNullOrEmpty(rule.Title)) ||
					rule.Title == title)
				);


				if (rule == null) {
					WriteLog("rule is null");
					if (_previousFnState == currentState) {
						return;
					}

					if (_previousFnState == true) {
						await _fnLock.Disable();
					} else { 
						await _fnLock.Enable();
					}

					return;
				}


				if (!rule.IsRuleActive) {
					WriteLog("rule is not active");
					return;
				}

				WriteLog($"process: {rule.ProcessName} | rule is active: {rule.IsRuleActive} | Fn is active: {rule.IsFnActive}");

				if (rule.IsFnActive) {
					await _fnLock.Enable();
				} else {
					await _fnLock.Disable();
				}

				_previousFocusedWindow = title;
				_previousFnState = currentState;
			}

			LoadCurrentState();
		}


		public void WindowsListView_ToggleChanged(object sender, RoutedEventArgs e) {
			if (sender is not ToggleSwitch toggleSwitch)
				return;

			if (toggleSwitch.DataContext is WindowInfo rule) {
				if (toggleSwitch.IsOn) {
					rule.IsFnActive = true;
				} else {
					rule.IsFnActive = false;
				}
			}

			Settings.SaveSettings(_settings.ToList());
		}

		private async void LoadSettings() {
			var savedSettings = await Settings.LoadSettings();
			_settings = new ObservableCollection<WindowInfo>(savedSettings ?? new List<WindowInfo>());
			WindowsListView.ItemsSource = _settings;
		}


		private async void AddRule(object sender, RoutedEventArgs e) {
			// Создаем экземпляр нашего списка процессов
			var picker = new ProcessPickerContent();

			// Создаем диалоговое окно
			ContentDialog dialog = new ContentDialog {
				Title = "Add new rule",
				Content = picker,
				PrimaryButtonText = "Add new rule",
				CloseButtonText = "Cancel",
				MinWidth = 1000,
				XamlRoot = Content.XamlRoot,
				FullSizeDesired = false
			};

			// ХАК: Переопределяем встроенные ограничения размера WinUI 3
			dialog.Resources["ContentDialogMaxWidth"] = 800; // Укажите нужную ширину
															 //dialog.Resources["ContentDialogMaxHeight"] = 800;  // Укажите нужную высоту

			var result = await dialog.ShowAsync();

			// Если нажата кнопка "Добавить" и процесс выбран
			if (result == ContentDialogResult.Primary && picker.SelectedProcess != null) {
				var newRule = picker.SelectedProcess;
				newRule.IsFnActive = true;
				newRule.IsRuleActive = true;

				_settings.Add(newRule);

				// Обновляем отображение в главном окне
				RefreshWindows();
			}
		}

		private void RuleStatus_Clicked(object sender, RoutedEventArgs e) {
			var checkbox = sender as CheckBox;
			// DataContext содержит твой объект WindowInfo для этой строки
			var rule = checkbox.DataContext as WindowInfo;

			if (rule == null) {
				WriteLog("Somehow rule is null");
				return;
			}

			if (checkbox.IsChecked == true) {
				rule.IsRuleActive = true;
			} else {
				rule.IsRuleActive = false;
			}

			WriteLog($"Правило для процесса {rule.ProcessName} теперь имеет статус {rule.IsRuleActive}");

			Settings.SaveSettings(_settings.ToList());
		}

		//public void WriteLog(string message) {
		//	DispatcherQueue.TryEnqueue(() => {
		//		Logs.Text += ($"[{DateTime.Now:HH:mm:ss}] {message}\r\n");

		//		// Перемещает "каретку" (курсор) в конец текста
		//		Logs.SelectionStart = Logs.Text.Length;
		//	});
		//}

		public ObservableCollection<string> LogLines { get; set; } = new ObservableCollection<string>();

		public void WriteLog(string message) {
			DispatcherQueue.TryEnqueue(() =>
			{
				// 2. Формируем строку лога
				string logEntry = $"[{DateTime.Now:HH:mm:ss}] {message}";

				// 3. Добавляем в коллекцию (ListView обновится автоматически)
				LogLines.Add(logEntry);

				// 4. Реализация автоскролла к последней строке
				// Проверяем, что в коллекции есть элементы, и скроллим к последнему
				if (LogLines.Count > 0) {
					LogsListView.ScrollIntoView(LogLines[LogLines.Count - 1]);
				}
			});
		}
	}
}
