using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

using H.NotifyIcon;

using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

using SmartFnKeys.Hardware;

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

		// Держим ссылки: AppWindow.SetIcon не владеет HICON — если Icon соберёт GC,
		// его финализатор вызовет DestroyIcon и иконка окна отвалится. Трей-иконку держим
		// по той же причине и освобождаем вместе с окном.
		private Icon? _windowIcon;
		private Icon? _trayIcon;

		// Константы из Win32 API
		private const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016;
		private const uint EVENT_SYSTEM_MINIMIZEEND = 0x0017;
		private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
		private const uint WINEVENT_OUTOFCONTEXT = 0;

		private readonly FnLockFeature _fnLock = new();

		private delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

		private static WinEventDelegate _delegate;
		private static IntPtr _hookHandle;

		private IntPtr _previousFocusedWindow = IntPtr.Zero;
		private string _previousFocusedTitle = "Unknown"; // Добавь это поле в начало класса
		//private bool _previousFnState = false;
		List<WindowInfo> _windowFnStatuses = new List<WindowInfo>();
		ObservableCollection<WindowInfo> _settings = new ObservableCollection<WindowInfo>();
		public ObservableCollection<string> LogLines { get; set; } = new ObservableCollection<string>();

		// Сквозной номер события — объединяет все decision-log записи одного действия
		// (смена фокуса, добавление правила, переключение тумблера в UI и т.п.), чтобы
		// агент/человек мог восстановить всю цепочку по одному eventId.
		private int _focusEventCounter;

		private int NewEventId() => Interlocked.Increment(ref _focusEventCounter);

		private static readonly SemaphoreSlim DecisionLogLock = new(1, 1);
		private static readonly string DecisionLogDirectory = AppPaths.DataDirectory;
		private static readonly string DecisionLogPath = AppPaths.DecisionLogFile;
		private const long DecisionLogMaxBytes = 5 * 1024 * 1024;
		private static readonly JsonSerializerOptions DecisionLogJsonOptions = new(DecisionLogContext.Default.Options) {
			Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
			TypeInfoResolver = DecisionLogContext.Default
		};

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
			"DirectUIHWND",                // Иногда используется в старых системных диалогах
			"NotifyIconOverflowWindow"  // окошко трея со всеми иконками
		};

		public ICommand TrayIconCommand { get; }
		public ICommand MenuOpenCommand { get; }
		public ICommand MenuHideCommand { get; }
		public ICommand MenuExitCommand { get; }

		public string AppVersion => $"Version {Assembly.GetExecutingAssembly().GetName().Version}";
		public MainWindow() {
			// Создаем команду, которая будет срабатывать при клике на иконку
			var command = new Microsoft.UI.Xaml.Input.StandardUICommand();
			command.ExecuteRequested += (s, e) => {
				DispatcherQueue.TryEnqueue(() => {
					this.Activate();
				});
			};
			TrayIconCommand = command;

			// --- ДОБАВЛЯЕМ КОМАНДУ "ОТКРЫТЬ ОКНО" ---
			var openCommand = new Microsoft.UI.Xaml.Input.StandardUICommand();
			openCommand.ExecuteRequested += (s, e) => {
				DispatcherQueue.TryEnqueue(() => {
					this.Activate(); // Принудительно выводим окно на экран
				});
			};
			MenuOpenCommand = openCommand;

			// --- ДОБАВЛЯЕМ КОМАНДУ "Закрыть ОКНО" ---
			var hideCommand = new Microsoft.UI.Xaml.Input.StandardUICommand();
			hideCommand.ExecuteRequested += (s, e) => {
				DispatcherQueue.TryEnqueue(() => {
					this.AppWindow.Hide();
				});
			};
			MenuHideCommand = hideCommand;

			// --- ДОБАВЛЯЕМ КОМАНДУ "ВЫХОД" ---
			var exitCommand = new Microsoft.UI.Xaml.Input.StandardUICommand();
			exitCommand.ExecuteRequested += (s, e) => {
				StopListening(); // Снимаем хуки
				Microsoft.UI.Xaml.Application.Current.Exit(); // Корректно закрываем приложение
			};
			MenuExitCommand = exitCommand;

			// Перехватываем закрытие на крестик, чтобы окно просто пряталось
			AppWindow.Closing += (s, e) => {
				e.Cancel = true;
				AppWindow.Hide();
			};

			// --- ДОБАВЬ ЭТОТ БЛОК НИЖЕ ДЛЯ ПЕРЕХВАТА КНОПКИ "СВЕРНУТЬ" ---
			AppWindow.Changed += (s, e) =>
			{
				// Проверяем, изменилось ли состояние отображения окна
				if (!e.DidPresenterChange) {
					return;
				}
				// Если окно попытались свернуть
				if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter overlappedPresenter &&
					overlappedPresenter.State == Microsoft.UI.Windowing.OverlappedPresenterState.Minimized) {
					// 1. Сначала восстанавливаем внутреннее состояние окна из "минимизированного",
					// чтобы при следующем открытии оно не появилось свернутым на панели задач.
					overlappedPresenter.Restore();

					// 2. Полностью скрываем его с экрана и панели задач в трей.
					AppWindow.Hide();

					LogDecision(NewEventId(), "window-minimized-to-tray", "Приложение свёрнуто в трей через кнопку минимизации.");
				}
			};

			InitializeComponent();
#if !DEBUG
			LogsTab.Visibility = Visibility.Collapsed;
			MainTabView.SelectedItem = RulesTab;
#endif


			SetIcons();
			// ItemsSource назначает только LoadSettings: при двух назначениях подряд список
			// успевает построиться на пустой коллекции, и x:Bind не доставляет значение
			// в CheckBox.IsChecked (bool?) — чекбокс остаётся в неопределённом состоянии.
			LoadSettings();
			//Activated += MainWindow_Activated;
			StartListening();
			// Подписываемся на закрытие окна
			Closed += MainWindow_Closed;
		}


		private void MainWindow_Closed(object sender, WindowEventArgs args) {
			// ОСТАНОВКА ХУКА: Обязательно снимаем системный хук при выходе
			StopListening();

			_windowIcon?.Dispose();
			_trayIcon?.Dispose();
		}

		[DllImport("user32.dll", CharSet = CharSet.Auto)]
		private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

		private void SetIcons() {
			// Имя ресурса задаётся через LogicalName в csproj и регистрозависимо.
			const string iconResourceName = "SmartFn.ico";

			try {
				using var stream = typeof(App).Assembly.GetManifestResourceStream(iconResourceName)
					?? throw new InvalidOperationException($"Ресурс '{iconResourceName}' не найден в сборке");

				_windowIcon = new Icon(stream);
				AppWindow.SetIcon(Win32Interop.GetIconIdFromIcon(_windowIcon.Handle));

				stream.Position = 0;

				_trayIcon = new Icon(stream, 16, 16);
				MyTrayIcon.Icon = _trayIcon;
			} catch (Exception ex) {
				LogDecision(NewEventId(), "icon-set-failed", $"Не удалось установить иконку: {ex.Message}",
					new DecisionLogEntry { ExceptionType = ex.GetType().Name, ExceptionMessage = ex.Message });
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

		[DllImport("user32.dll", SetLastError = true)]
		private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

		private const int GWL_EXSTYLE = -20;
		private const int WS_EX_TOOLWINDOW = 0x00000080;

		private void WinEventProc(IntPtr hWinEventHook, uint eventType, IntPtr hWnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime) {
			// idObject == 0 означает, что событие произошло с самим окном, а не с его элементами
			if (idObject != 0) {
				return;
			}

			// Получаем хэндл главного окна вашего приложения (WinRT / WinUI 3 способ)
			IntPtr myWindowHandle = WinRT.Interop.WindowNative.GetWindowHandle(this);

			if (hWnd == myWindowHandle) {
				// Пользователь переключился на окно вашей утилиты. Игнорируем.
				LogDecision(NewEventId(), "own-window-skip", "[Пропущено] Собственное окно", new DecisionLogEntry { Hwnd = hWnd.ToInt64() });
				return;
			}

			// 3. Получаем заголовок окна
			//StringBuilder titleBuilder = new StringBuilder(256);
			//WindowsList.GetWindowText(hWnd, titleBuilder, 256);
			//string title = titleBuilder.ToString();

			if (eventType == EVENT_SYSTEM_FOREGROUND) {
				ProcessWindows(hWnd, NewEventId());
			} else if (eventType == EVENT_SYSTEM_MINIMIZESTART) {
				//WriteLog($"Окно {title} сворачивается. Хэндл: {hWnd}");
				// Здесь можно вызвать вашу логику SmartFn
			} else if (eventType == EVENT_SYSTEM_MINIMIZEEND) {
				//WriteLog($"Окно {title} разворачивается. Хэндл: {hWnd}");
				// Здесь можно вызвать вашу логику SmartFn
			}
		}

		// Импорт функций Windows API
		[DllImport("user32.dll")]
		private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

		[DllImport("user32.dll")]
		private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

		// Применяет состояние Fn, только если окно всё ещё в фокусе.
		// Без этой проверки обработчики гонятся: Disable() ждёт подтверждения от драйвера до ~500 мс,
		// и за это время следующее событие фокуса успевает записать своё состояние поверх.
		private async Task ApplyFnStateAsync(IntPtr hWnd, int eventId, bool enable, List<DecisionLogEntry> pending, bool force = false) {
			if (!force && WindowsList.GetForegroundWindow() != hWnd) {
				// Аномалия: пишем сразу, минуя буфер, даже если состояние не менялось.
				LogDecision(eventId, "stale-event", $"Окно уже не в фокусе, состояние Fn не меняем (enable={enable})",
					new DecisionLogEntry { Hwnd = hWnd.ToInt64(), IsFnActive = enable });
				return;
			}

			// Если Fn уже в нужном состоянии — ни драйвер не трогаем, ни лог не засоряем.
			// Сверяемся с самим драйвером, а не с запомненным значением: пользователь мог
			// переключить Fn вручную, мимо приложения.
			if (await _fnLock.GetCurrentState() == enable) {
				pending.Clear();
				return;
			}

			if (enable)
				await _fnLock.Enable();
			else
				await _fnLock.Disable();

			_ = AppendDecisionLogAsync(pending.ToArray());
			pending.Clear();
		}

		// async void: исключение отсюда поймать некому, оно уронит процесс. Драйвер Lenovo
		// может перестать отвечать в любой момент (а на не-Lenovo его нет вовсе), поэтому
		// вся работа идёт в Task-методе под try, а наружу торчит только эта обёртка.
		private async void ProcessWindows(IntPtr hWnd, int eventId, string reason = "focus-changed", bool forceRecheck = false) {
			try {
				await ProcessWindowsAsync(hWnd, eventId, reason, forceRecheck);
			} catch (Exception ex) {
				LogDecision(eventId, "process-windows-failed", $"Обработка окна прервана ошибкой: {ex.Message}",
					new DecisionLogEntry {
						Hwnd = hWnd.ToInt64(),
						Reason = reason,
						ExceptionType = ex.GetType().Name,
						ExceptionMessage = ex.Message
					});
			}
		}

		private async Task ProcessWindowsAsync(IntPtr hWnd, int eventId, string reason, bool forceRecheck) {
			// Записи этого события копятся здесь: в файл уйдут, только если состояние Fn изменится.
			var pending = new List<DecisionLogEntry>();


			StringBuilder titleBuilder = new StringBuilder(256);
			WindowsList.GetWindowText(hWnd, titleBuilder, 256);
			string title = titleBuilder.ToString();

			string titleShort = title.Trim();
			titleShort = titleShort.Length > 40 ? titleShort[..40] : titleShort;

			// forceRecheck нужен, когда правило меняется программно (например, только что добавлено)
			// и его нужно применить к уже сфокусированному окну, а не только к следующей смене фокуса.
			if (!forceRecheck && _previousFocusedWindow == hWnd) {
				LogDecision(pending, eventId, "same-window", $"Тоже самое окно {titleShort}",
					new DecisionLogEntry { Hwnd = hWnd.ToInt64(), Title = titleShort, Reason = reason });
				return;
			}

			// Узнаём класс окна через Win32 API
			StringBuilder classBuilder = new StringBuilder(256);
			GetClassName(hWnd, classBuilder, classBuilder.Capacity);
			string className = classBuilder.ToString();

			// ФИЛЬТР 0: Служебные окна оболочки (трей, Alt+Tab, флайауты громкости и батареи)
			// помечены WS_EX_TOOLWINDOW и не имеют кнопки на панели задач. Состояние Fn не трогаем
			// вообще и не запоминаем такое окно как предыдущее: клик по трею не должен ничего менять,
			// а возврат в исходное окно должен обработаться как обычная смена фокуса.
			if ((GetWindowLong(hWnd, GWL_EXSTYLE) & WS_EX_TOOLWINDOW) != 0) {
				LogDecision(pending, eventId, "tool-window-skipped", $"[Пропущено] Служебное окно оболочки: {className}",
					new DecisionLogEntry { Hwnd = hWnd.ToInt64(), Title = titleShort, ClassName = className, Reason = reason });
				return;
			}

			_previousFocusedWindow = hWnd;

			// ФИЛЬТР 1: Если класс системный — мгновенно выходим, не тратя ресурсы на заголовки и процессы
			if (SystemWindowClasses.Contains(className)) {
				LogDecision(pending, eventId, "system-class-filtered", $"[Выключено] Системный класс: {className}",
					new DecisionLogEntry { Hwnd = hWnd.ToInt64(), Title = titleShort, ClassName = className, Reason = reason });
				await ApplyFnStateAsync(hWnd, eventId, false, pending, forceRecheck);
				return;
			}

			// Фильтр В: Исключаем другие системные интерфейсы Windows 10/11
			string? processName = GetProcessNameByHWnd(hWnd);

			if (processName == null) {
				LogDecision(pending, eventId, "process-name-unavailable", "[Выключено] Не удалось определить имя процесса",
					new DecisionLogEntry { Hwnd = hWnd.ToInt64(), Title = titleShort, ClassName = className, Reason = reason });
				await ApplyFnStateAsync(hWnd, eventId, false, pending, forceRecheck);
				return;
			}

			if (processName.Equals("StartMenuExperienceHost.exe", StringComparison.OrdinalIgnoreCase) ||
				processName.Equals("SearchHost.exe", StringComparison.OrdinalIgnoreCase) ||
				processName.Equals("UserSSCtrl.exe", StringComparison.OrdinalIgnoreCase) ||
				processName.Equals("ShellExperienceHost.exe", StringComparison.OrdinalIgnoreCase)) {
				LogDecision(pending, eventId, "system-exe-filtered", $"[Выключено] Системный exe: {processName}",
					new DecisionLogEntry { Hwnd = hWnd.ToInt64(), ProcessName = processName, Title = titleShort, Reason = reason });
				await ApplyFnStateAsync(hWnd, eventId, false, pending, forceRecheck);
				return;
			}

			bool currentState = await _fnLock.GetCurrentState();

			LogDecision(pending, eventId, "focus-changed",
				$"\n[Смена фокуса] {processName} | Окно: {_previousFocusedTitle} → {titleShort}; Текущий стейт {currentState}",
				new DecisionLogEntry { Hwnd = hWnd.ToInt64(), ProcessName = processName, PreviousTitle = _previousFocusedTitle, Title = titleShort, CurrentFnLockOn = currentState, Reason = reason });

			_previousFocusedTitle = titleShort;

			GetWindowThreadProcessId(hWnd, out uint processId);

			try {
				using (Process proc = Process.GetProcessById((int)processId)) {
					processName = proc.MainModule?.ModuleName ?? processName;
				}
			} catch {
				// Игнорируем процессы, к которым нет доступа (системные) — оставляем ранее определённое имя.
			}

			// Фильтруем настройки только по имени процесса
			var rulesForProcess = _settings
				.Where(r => r.ProcessName.Equals(processName, StringComparison.OrdinalIgnoreCase))
				.ToList();

			// Снимок всех кандидатов (не только победителя) — чтобы агент видел, почему конкретное
			// правило совпало/не совпало по Title, а не только итоговый результат.
			var candidates = rulesForProcess.Select(r => new RuleCandidate(
				r.Title, r.IsRuleActive, r.IsFnActive,
				!string.IsNullOrWhiteSpace(r.Title) && title.Contains(r.Title, StringComparison.OrdinalIgnoreCase)
			)).ToList();

			// Сначала ищем правило, у которого Title является частью заголовка окна (title),
			// если такого нет — берём дефолтное (с пустым Title)
			var rule = rulesForProcess.FirstOrDefault(r =>
						   !string.IsNullOrWhiteSpace(r.Title) &&
						   title.Contains(r.Title, StringComparison.OrdinalIgnoreCase))
					   ?? rulesForProcess.FirstOrDefault(r => string.IsNullOrWhiteSpace(r.Title));

			LogDecision(pending, eventId, "rule-lookup",
				$"Поиск правила для {processName}: кандидатов {candidates.Count}, выбрано: {(string.IsNullOrEmpty(rule?.Title) ? "(без Title)" : rule.Title)}",
				new DecisionLogEntry { ProcessName = processName, Title = titleShort, Candidates = candidates, MatchedRuleTitle = rule?.Title });

			if (rule == null) {
				LogDecision(pending, eventId, "rule-not-found", $"Правило для {processName} не найдено -> Отключаем Fn",
					new DecisionLogEntry { ProcessName = processName, Title = titleShort });
				await ApplyFnStateAsync(hWnd, eventId, false, pending, forceRecheck);
				return;
			}

			if (!rule.IsRuleActive) {
				LogDecision(pending, eventId, "rule-inactive", $"Автоматика для {rule.ProcessName} отключена пользователем (IsRuleActive == false)",
					new DecisionLogEntry { ProcessName = rule.ProcessName, RuleTitle = rule.Title });
				return;
			}

			LogDecision(pending, eventId, "rule-applied",
				$"Применяем правило: {rule.ProcessName} | title=\"{rule.Title}\" | IsFnActive={rule.IsFnActive}",
				new DecisionLogEntry { ProcessName = rule.ProcessName, RuleTitle = rule.Title, IsFnActive = rule.IsFnActive });

			if (rule.IsFnActive) {
				await ApplyFnStateAsync(hWnd, eventId, true, pending, forceRecheck);
			} else {
				await ApplyFnStateAsync(hWnd, eventId, false, pending, forceRecheck);
			}

			LoadCurrentState();
		}


		public void WindowsListView_ToggleChanged(object sender, RoutedEventArgs e) {
			if (sender is not ToggleSwitch toggleSwitch)
				return;

			if (toggleSwitch.DataContext is WindowInfo rule) {
				rule.IsFnActive = toggleSwitch.IsOn;

				LogDecision(NewEventId(), "rule-fn-active-toggled",
					$"Для правила {rule.ProcessName} состояние Fn при совпадении теперь: {(rule.IsFnActive ? "включено" : "выключено")}",
					new DecisionLogEntry { ProcessName = rule.ProcessName, RuleTitle = rule.Title, IsFnActive = rule.IsFnActive });
			}

			Settings.SaveSettingsDebounced(_settings.ToList());
		}

		public void SaveSettings(object sender, TextChangedEventArgs e) {
			Settings.SaveSettingsDebounced(_settings.ToList());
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

				LogDecision(NewEventId(), "rule-added",
					$"Добавлено правило: {newRule.ProcessName} (title=\"{newRule.Title}\")",
					new DecisionLogEntry { ProcessName = newRule.ProcessName, RuleTitle = newRule.Title, IsFnActive = newRule.IsFnActive, IsRuleActive = newRule.IsRuleActive });

				// Сохраняем новое правило на диск
				await Settings.SaveSettings(_settings.ToList());

				// Обновляем отображение в главном окне
				RefreshWindows();

				// Применяем правило к текущему окну, если оно соответствует новому правилу.
				// forceRecheck: true — иначе ProcessWindows сразу выйдет по проверке "то же самое окно",
				// т.к. _previousFocusedWindow уже равен текущему hWnd.
				if (_previousFocusedWindow != IntPtr.Zero) {
					ProcessWindows(_previousFocusedWindow, NewEventId(), "rule-added-recheck", forceRecheck: true);
				}
			}
		}

		private void RuleStatus_Clicked(object sender, RoutedEventArgs e) {
			var checkbox = sender as CheckBox;
			// DataContext содержит твой объект WindowInfo для этой строки
			var rule = checkbox.DataContext as WindowInfo;

			if (rule == null) {
				LogDecision(NewEventId(), "rule-status-toggle-error", "Не удалось определить правило для чекбокса");
				return;
			}

			rule.IsRuleActive = checkbox.IsChecked == true;

			LogDecision(NewEventId(), "rule-active-toggled",
				$"Правило для процесса {rule.ProcessName} теперь имеет статус IsRuleActive={rule.IsRuleActive}",
				new DecisionLogEntry { ProcessName = rule.ProcessName, RuleTitle = rule.Title, IsRuleActive = rule.IsRuleActive });

			Settings.SaveSettingsDebounced(_settings.ToList());
		}


		public void WriteLog(string message) {
		#if DEBUG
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
		#endif
		}

		// Записывает один шаг принятия решения одновременно в UI-лог (человеку) и в
		// decision-log.jsonl на диске (для последующего разбора агентом/скриптом): одна
		// строка = один JSON-объект с eventId, stage и произвольными структурированными данными.
		// Все decision-log записи одного переключения фокуса используют общий eventId,
		// так что по нему можно восстановить всю цепочку "почему правило не сработало".
		// Запись в буфер события: уйдёт в файл только если событие изменит состояние Fn.
		private void LogDecision(List<DecisionLogEntry> pending, int eventId, string stage, string humanMessage, DecisionLogEntry? details = null) {
#if DEBUG
			WriteLog(humanMessage);

			pending.Add((details ?? new DecisionLogEntry()) with {
				Ts = DateTime.Now.ToString("O"),
				EventId = eventId,
				Stage = stage,
				Message = humanMessage
			});
#endif
		}

		private void LogDecision(int eventId, string stage, string humanMessage, DecisionLogEntry? details = null) {
#if DEBUG
			WriteLog(humanMessage);

			var entry = (details ?? new DecisionLogEntry()) with {
				Ts = DateTime.Now.ToString("O"),
				EventId = eventId,
				Stage = stage,
				Message = humanMessage
			};

			_ = AppendDecisionLogAsync(entry);
#endif
		}

		private Task AppendDecisionLogAsync(DecisionLogEntry entry) => AppendDecisionLogAsync(new[] { entry });

		private async Task AppendDecisionLogAsync(IReadOnlyList<DecisionLogEntry> entries) {
			if (entries.Count == 0)
				return;

			try {
				var json = string.Concat(entries.Select(e => JsonSerializer.Serialize(e, DecisionLogJsonOptions) + Environment.NewLine));

				await DecisionLogLock.WaitAsync().ConfigureAwait(false);
				try {
					Directory.CreateDirectory(DecisionLogDirectory);

					// Простая защита от бесконечного роста файла при работе в фоне неделями.
					if (File.Exists(DecisionLogPath) && new FileInfo(DecisionLogPath).Length > DecisionLogMaxBytes)
						File.Move(DecisionLogPath, DecisionLogPath + ".old", true);

					await File.AppendAllTextAsync(DecisionLogPath, json).ConfigureAwait(false);
				} finally {
					DecisionLogLock.Release();
				}
			} catch (Exception ex) {
				// Ошибку обязательно показываем в UI-логе, а не только в Debug.WriteLine —
				// иначе она видна только при запуске под отладчиком, а не в собранном exe.
				WriteLog($"[decision-log] Не удалось записать в {DecisionLogPath}: {ex}");
			}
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
