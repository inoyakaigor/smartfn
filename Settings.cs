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
        private string _saveDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Igor Zviagintsev"
        );

        private string SaveFileName => Path.Combine(_saveDirectory, "settings.json");
        public async Task SaveSettings(List<WindowInfo> list) {
            try
            {
                if (!Directory.Exists(_saveDirectory))
                {
                    Directory.CreateDirectory(_saveDirectory);
                }

                string json = JsonSerializer.Serialize(list);
                await File.WriteAllTextAsync(SaveFileName, json);
            }
            catch (Exception ex) {
                Debug.WriteLine(ex);
            }
        }

        public async Task<List<WindowInfo>?> LoadSettings(List<WindowInfo> list)
        {
            if (!File.Exists(SaveFileName))
            {
                return null;
            }
            try
            {
                string json = await File.ReadAllTextAsync(SaveFileName);
                return JsonSerializer.Deserialize<List<WindowInfo>>(json);
            } catch (Exception ex)
            {
                Debug.WriteLine(ex);
                return null;
            }
        }
    }
}
