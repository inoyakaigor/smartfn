using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

using LenovoLegionToolkit;

using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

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

		// Константы из Win32 API
		private const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016;
		private const uint EVENT_SYSTEM_MINIMIZEEND = 0x0017;
		private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
		private const uint WINEVENT_OUTOFCONTEXT = 0;

		private readonly FnLockFeature _fnLock = new();

		private delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

		private static WinEventDelegate _delegate;
		private static IntPtr _hookHandle;

		private string _previousFocusedWindow = string.Empty;
		private bool _previousFnState = false;
		List<WindowInfo> _windowFnStatuses = new List<WindowInfo>();
		ObservableCollection<WindowInfo> _settings = new ObservableCollection<WindowInfo>();
		public ObservableCollection<string> LogLines { get; set; } = new ObservableCollection<string>();

		// Список классов окон Windows, которые мы полностью игнорируем
		private static readonly HashSet<string> SystemWindowClasses = new(StringComparer.OrdinalIgnoreCase)
		{
			"Shell_TrayWnd",          // Сама панель задач (Taskbar)
			"Shell_SecondaryTrayWnd", // Панель задач на втором/третьем мониторе
			"Progman",                // Главный слой Рабочего стола (Program Manager)
			"WorkerW",                // Живые обои или активный слой Рабочего стола
			"Windows.UI.Core.CoreWindow", // Меню Пуск, панель уведомлений, системные UI-контейнеры
			"EdgeUiInputTopWndClass", // Панели жестов Windows
			"Button",                  // Кнопка "Пуск" (в некоторых версиях Windows имеет свой хэндл)
			"MultitaskingViewFrame",      // Интерфейс "Представление задач" (Task View / Alt+Tab в Win 10/11)
			"TaskSwitcherWnd",            // Классический старый Alt+Tab контейнер
			"DirectUIHWND"                // Иногда используется в старых системных диалогах
		};

		public MainWindow() {
			InitializeComponent();
			SetTitleBarIcon();
			RefreshWindows();
			LoadSettings();
			//Activated += MainWindow_Activated;
			StartListening();
			// Подписываемся на закрытие окна
			Closed += MainWindow_Closed;
		}

		private void MainWindow_Closed(object sender, WindowEventArgs args) {
			// ОСТАНОВКА ХУКА: Обязательно снимаем системный хук при выходе
			StopListening();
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

		public void StartListening() {
			_delegate = new WinEventDelegate(WinEventProc);

			// Регистрируем хук на диапазон событий от MINIMIZESTART до MINIMIZEEND
			_hookHandle = SetWinEventHook(
				EVENT_SYSTEM_FOREGROUND,
				EVENT_SYSTEM_FOREGROUND,
				IntPtr.Zero,
				_delegate,
				0, 0,
				WINEVENT_OUTOFCONTEXT
			);

			if (_hookHandle == IntPtr.Zero) {
				Debug.WriteLine("КРИТИЧЕСКАЯ ОШИБКА: Не удалось установить системный хук!");
			} else {
				Debug.WriteLine($"Хук успешно запущен. Хэндл: {_hookHandle}");
			}
		}

		public void StopListening() {
			// Проверяем, что хук действительно был запущен
			if (_hookHandle != IntPtr.Zero) {
				// Говорим Windows: "Убери этот хук, мы закрываемся"
				bool success = UnhookWinEvent(_hookHandle);

				if (success) {
					Debug.WriteLine("Хук успешно снят.");
					_hookHandle = IntPtr.Zero; // Обнуляем, чтобы не снять повторно
				}
			}
		}

		[DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
		private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

		private void WinEventProc(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime) {
			// idObject == 0 означает, что событие произошло с самим окном, а не с его элементами
			if (idObject != 0) {
				return;
			}

			// Получаем хэндл главного окна вашего приложения (WinRT / WinUI 3 способ)
			IntPtr myWindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(this);

			if (hwnd == myWindowHandle) {
				// Пользователь переключился на окно вашей утилиты. Игнорируем.
				return;
			}

			// 2. Узнаем класс окна через Win32 API
			StringBuilder classBuilder = new StringBuilder(256);
			GetClassName(hwnd, classBuilder, classBuilder.Capacity);
			string className = classBuilder.ToString();

			// ФИЛЬТР 1: Если класс системный — мгновенно выходим, не тратя ресурсы на заголовки и процессы
			if (SystemWindowClasses.Contains(className)) {
				WriteLog($"[Пропущено] Системный класс: {className}"); // Раскомментируйте для отладки
				return;
			}

			// 3. Получаем заголовок окна
			StringBuilder titleBuilder = new StringBuilder(256);
			WindowsList.GetWindowText(hwnd, titleBuilder, 256);
			string title = titleBuilder.ToString();

			// Фильтр А: Если заголовок пустой — пропускаем (это панель задач, обои, скрытые окна)
			if (string.IsNullOrWhiteSpace(title)) {
				return;
			}

			// Фильтр В: Исключаем другие системные интерфейсы Windows 10/11
			string? processName = GetProcessNameByHWnd(hwnd);
			if (processName.Equals("StartMenuExperienceHost.exe", StringComparison.OrdinalIgnoreCase) ||
				processName.Equals("SearchHost.exe", StringComparison.OrdinalIgnoreCase) ||
				processName.Equals("ShellExperienceHost.exe", StringComparison.OrdinalIgnoreCase)) {
				return;
			}

			if (eventType == EVENT_SYSTEM_FOREGROUND) {
				WriteLog($"Окно {title} в фокусе. Хэндл: {hwnd}");
				ProcessWindows();
			} else if (eventType == EVENT_SYSTEM_MINIMIZESTART) {
				WriteLog($"Окно {title} сворачивается. Хэндл: {hwnd}");
				// Здесь можно вызвать вашу логику SmartFn
			} else if (eventType == EVENT_SYSTEM_MINIMIZEEND) {
				WriteLog($"Окно {title} разворачивается. Хэндл: {hwnd}");
				// Здесь можно вызвать вашу логику SmartFn
			}
		}

		// Импорт функций Windows API
		[DllImport("user32.dll")]
		private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

		[DllImport("user32.dll")]
		private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

		private async void ProcessWindows() {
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


		public void WriteLog(string message) {
			DispatcherQueue.TryEnqueue(() => {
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

		// Вспомогательный метод получения имени процесса по хэндлу окна
		private string? GetProcessNameByHWnd(IntPtr hwnd) {
			GetWindowThreadProcessId(hwnd, out uint processId);
			if (processId == 0) {
				return null;
			}

			try {
				using (Process proc = Process.GetProcessById((int)processId)) {
					return proc.MainModule?.ModuleName;
				}
			} catch {
				return null; // Для системных процессов без доступа к MainModule
			}
		}
	}
}
