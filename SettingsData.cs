namespace SmartFnKeys
{
	/// <summary>
	/// Data transfer object for settings serialization.
	/// Used with JsonSourceGenerator for trimmed/AOT-compatible serialization.
	/// </summary>
	public record SettingsData(string Title, string ProcessName, bool IsFnActive, bool IsRuleActive);
}
