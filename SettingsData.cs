namespace SmartFnKeys
{
	/// <summary>
	/// Data transfer object for settings serialization.
	/// Used with JsonSourceGenerator for trimmed/AOT-compatible serialization.
	/// </summary>
	/// <remarks>
	/// FullPath со значением по умолчанию: настройки, сохранённые до его появления,
	/// читаются без ошибки — там просто не будет пути.
	/// </remarks>
	public record SettingsData(string Title, string ProcessName, bool IsFnActive, bool IsRuleActive, string? FullPath = null);
}
