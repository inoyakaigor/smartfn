using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SmartFnKeys
{
	class Settings
	{
		// Один экземпляр на всё приложение. System.Text.Json кеширует метаданные типов
		// внутри JsonSerializerOptions, поэтому новый объект на каждое сохранение сводил
		// бы кеш на нет и наращивал внутренние таблицы сериализатора.
		private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

		private static JsonSerializerOptions CreateJsonOptions()
		{
			var options = new JsonSerializerOptions(SettingsContext.Default.Options)
			{
				WriteIndented = true,
				Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
				TypeInfoResolver = SettingsContext.Default
			};
			return options;
		}

	    private static string _saveDirectory => AppPaths.DataDirectory;

        private static string SaveFileName => AppPaths.SettingsFile;

		/// <summary>Версия формата, которую понимает эта сборка.</summary>
		public const int CurrentVersion = 1;

		/// <summary>
		/// Галочка «Show logs tab». Живёт здесь, а не в MainWindow: сохраняется тем же
		/// файлом, что и правила, и должна быть известна до того, как окно их отрисует.
		/// </summary>
		public static bool ShowLogsTab { get; set; }

		/// <summary>
		/// Куда сообщать об ошибке записи. Debug.WriteLine в релизной сборке не существует,
		/// а молча потерянное сохранение пользователь замечает только после перезапуска.
		/// MainWindow подставляет сюда WriteLog.
		/// </summary>
		public static Action<string>? ReportError { get; set; }

		/// <summary>
		/// Файл настроек есть, но прочитать его не удалось. Сохранять в этом состоянии
		/// нельзя: запись затёрла бы правила пользователя пустым или частичным списком.
		/// </summary>
		private static bool _loadFailed;

		private static readonly TimeSpan SaveDebounce = TimeSpan.FromMilliseconds(500);
		private static CancellationTokenSource? _pendingSave;

		// Сохранения приходят с разных потоков: debounce-таймер работает в пуле, AddRule
		// ждёт SaveSettings напрямую, BackfillRulePath зовёт из хука фокуса. Без этого
		// два сохранения открывали один и тот же временный файл и одно из них терялось.
		private static readonly SemaphoreSlim SaveLock = new(1, 1);

		/// <summary>
		/// Сохраняет настройки не раньше чем через полсекунды после последнего вызова.
		/// Заголовок правила редактируется в TextBox с обработчиком TextChanged, то есть
		/// без задержки файл переписывался бы на каждый введённый символ.
		/// </summary>
		public static void SaveSettingsDebounced(List<WindowInfo> list) {
			_pendingSave?.Cancel();
			_pendingSave = new CancellationTokenSource();

			var token = _pendingSave.Token;
			var snapshot = list.ToList();

			_ = Task.Run(async () => {
				try {
					await Task.Delay(SaveDebounce, token);
					await SaveSettings(snapshot);
				} catch (TaskCanceledException) {
					// Пришёл следующий вызов — сохранит он.
				}
			});
		}

		public static async Task SaveSettings(List<WindowInfo> list) {
			if (_loadFailed) {
				ReportError?.Invoke("Settings were not saved: the existing settings file could not be read.");
				return;
			}

			await SaveLock.WaitAsync();

			try
			{
				if (!Directory.Exists(_saveDirectory))
				{
					Directory.CreateDirectory(_saveDirectory);
				}

				var settings = list.Select(w => new SettingsData(
					w.Title,
					w.ProcessName,
					w.IsFnActive,
					w.IsRuleActive,
					w.FullPath
				)).ToList();

				// Иконку складываем в кеш, пока путь к exe заведомо живой: к следующему
				// запуску приложение могут удалить, а иконка в списке правил нужна всё равно.
				foreach (var w in list)
					IconCache.Store(w.ProcessName, w.FullPath);

				string json = JsonSerializer.Serialize(new SettingsFile(CurrentVersion, ShowLogsTab, settings), JsonOptions);

				// Пишем через временный файл: прямая перезапись оставила бы обрезанный
				// settings.json, если приложение закроют или оно упадёт посреди записи.
				// Имя с номером процесса — чтобы вторая копия приложения (если она всё же
				// запустится мимо SingleInstance) не писала в тот же самый временный файл.
				var tempFile = $"{SaveFileName}.{Environment.ProcessId}.tmp";
				await File.WriteAllTextAsync(tempFile, json);
				File.Move(tempFile, SaveFileName, true);
			}
			catch (Exception ex) {
				Debug.WriteLine(ex);
				ReportError?.Invoke($"Could not save settings to {SaveFileName}: {ex.Message}");
			}
			finally {
				SaveLock.Release();
			}
		}

		/// <summary>
		/// Возвращает null, только если файла настроек нет вовсе. Нечитаемый файл — это
		/// не «настроек нет»: исключение уходит наверх, и приложение сообщает о проблеме
		/// вместо того, чтобы показать пустой список и затереть его первым же сохранением.
		/// </summary>
		/// <exception cref="UnsupportedSettingsVersionException">Файл новее этой сборки.</exception>
		/// <exception cref="JsonException">Файл повреждён.</exception>
		/// <exception cref="IOException">Файл не прочитался.</exception>
        public static async Task<List<WindowInfo>?> LoadSettings()
        {
            if (!File.Exists(SaveFileName))
            {
                return null;
            }

            try
            {
                string json = await File.ReadAllTextAsync(SaveFileName);
                List<SettingsData>? savedSettings;

                if (json.TrimStart().StartsWith('['))
                {
                    // Версия 0: файл был просто массивом правил, без настроек и без версии.
                    savedSettings = JsonSerializer.Deserialize<List<SettingsData>>(json, JsonOptions);
                    ShowLogsTab = false;
                }
                else
                {
                    var file = JsonSerializer.Deserialize<SettingsFile>(json, JsonOptions);

                    if (file == null) {
                        // "null" вместо объекта — такой же нечитаемый файл, как и битый JSON.
                        throw new JsonException($"{SaveFileName} contains no settings object.");
                    }

                    if (file.Version > CurrentVersion) {
                        throw new UnsupportedSettingsVersionException(file.Version, CurrentVersion);
                    }

                    savedSettings = file.Rules;
                    ShowLogsTab = file.ShowLogsTab;
                }

                if (savedSettings == null) {
                    throw new JsonException($"{SaveFileName} contains no rules list.");
                }

                // Правило без имени процесса сопоставить не с чем, а в ProcessWindows оно
                // роняло бы обработчик смены фокуса на ProcessName.Equals. Отбрасываем сразу:
                // settings.json правят руками, и пустое поле там вполне возможно.
                return savedSettings
                    .Where(s => !string.IsNullOrWhiteSpace(s.ProcessName))
                    .Select(s => new WindowInfo
                {
                    ProcessName = s.ProcessName,
                    IsFnActive = s.IsFnActive,
                    Title = s.Title ?? string.Empty,
                    IsRuleActive = s.IsRuleActive,
                    FullPath = s.FullPath ?? string.Empty,
                    AppIcon = IconCache.Load(s.ProcessName, s.FullPath)
                }).ToList();
            } catch (Exception ex)
            {
                Debug.WriteLine(ex);
                _loadFailed = true;
                throw;
            }
        }
    }
}
