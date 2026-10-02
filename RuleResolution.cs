using System.Collections.Generic;

namespace SmartFnKeys
{
	/// <summary>Что делать с Fn для окна, к которому перешёл фокус.</summary>
	public enum FnDecision
	{
		/// <summary>Правила нет — выключаем: поведение по умолчанию и fail-safe.</summary>
		Disable,
		Enable,
		/// <summary>Правило есть, но пользователь отключил для него автоматику.</summary>
		LeaveAsIs
	}

	/// <summary>
	/// Решение по окну вместе с разбором, как оно получено: Candidates нужны decision-log,
	/// чтобы по логу было видно, почему правило совпало или не совпало.
	/// </summary>
	public record RuleResolution(
		FnDecision Decision,
		WindowInfo? Rule,
		IReadOnlyList<RuleCandidate> Candidates);
}
