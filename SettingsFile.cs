using System.Collections.Generic;

namespace SmartFnKeys
{
	/// <summary>
	/// Корень settings.json. До версии 1 файл был просто массивом правил — такой формат
	/// читается как версия 0 и переписывается в новый при первом сохранении.
	/// </summary>
	/// <param name="Version">
	/// Растёт при несовместимом изменении формата. Файл с версией новее той, что знает
	/// приложение, не читается и не перезаписывается: иначе откат на старую сборку
	/// молча затёр бы настройки, сделанные в новой.
	/// </param>
	public record SettingsFile(int Version, bool ShowLogsTab, List<SettingsData> Rules);
}
