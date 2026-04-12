using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace SmartFnKeys
{
    class Settings
    {
        private static JsonSerializerOptions _JSONoptions => new JsonSerializerOptions {
			WriteIndented = true, // Включает "красивое" форматирование
		    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping // Чтобы кириллица не превращалась в коды типа \u0410
	    };

	    private static string _saveDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Igor Zviagintsev"
        );

        private static string SaveFileName => Path.Combine(_saveDirectory, "settings.json");
        public static async Task SaveSettings(List<WindowInfo> list) {
            try
            {
                if (!Directory.Exists(_saveDirectory))
                {
                    Directory.CreateDirectory(_saveDirectory);
                }

                var settings = list.Select(w => new
                {
                    w.Title,
                    w.ProcessName,
                    w.IsFnActive,
                    w.IsRuleActive,
                });

				string json = JsonSerializer.Serialize(settings, _JSONoptions);
                await File.WriteAllTextAsync(SaveFileName, json);
            }
            catch (Exception ex) {
                Debug.WriteLine(ex);
            }
        }

        public static async Task<List<WindowInfo>?> LoadSettings()
        {
            if (!File.Exists(SaveFileName))
            {
                return null;
            }

            try
            {
                string json = await File.ReadAllTextAsync(SaveFileName);
                var savedSettings = JsonSerializer.Deserialize<List<WindowInfo>>(json);

                if (savedSettings == null) {
                    return null;
                }

                return savedSettings.Select(s => new WindowInfo
                {
                    ProcessName = s.ProcessName,
                    IsFnActive = s.IsFnActive,
                    Title = s.Title,
                    IsRuleActive = s.IsRuleActive,
                    FullPath = string.Empty,
                    AppIcon = null
                }).ToList();
            } catch (Exception ex)
            {
                Debug.WriteLine(ex);
                return null;
            }
        }
    }
}
