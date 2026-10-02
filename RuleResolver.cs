using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartFnKeys
{
	/// <summary>
	/// Выбор правила для окна и решение по Fn. Вынесено из MainWindow отдельно от всего
	/// ввода-вывода: здесь нет ни хука, ни драйвера, ни логирования, поэтому логику можно
	/// проверить обычным тестом, не запуская приложение и не переключая окна руками.
	/// </summary>
	public static class RuleResolver
	{
		public static RuleResolution Resolve(IEnumerable<WindowInfo> rules, string processName, string windowTitle) {
			var forProcess = rules
				.Where(r => string.Equals(r.ProcessName, processName, StringComparison.OrdinalIgnoreCase))
				.ToList();

			var candidates = forProcess
				.Select(r => new RuleCandidate(r.Title, r.IsRuleActive, r.IsFnActive, TitleMatches(r.Title, windowTitle)))
				.ToList();

			// Правило с заголовком точнее общего, поэтому ищем его первым, и только если
			// ни одно не подошло — берём правило на весь процесс (с пустым Title).
			var rule = forProcess.FirstOrDefault(r => TitleMatches(r.Title, windowTitle))
					   ?? forProcess.FirstOrDefault(r => string.IsNullOrWhiteSpace(r.Title));

			if (rule is null)
				return new RuleResolution(FnDecision.Disable, null, candidates);

			if (!rule.IsRuleActive)
				return new RuleResolution(FnDecision.LeaveAsIs, rule, candidates);

			return new RuleResolution(rule.IsFnActive ? FnDecision.Enable : FnDecision.Disable, rule, candidates);
		}

		private static bool TitleMatches(string? ruleTitle, string windowTitle) =>
			!string.IsNullOrWhiteSpace(ruleTitle) &&
			windowTitle.Contains(ruleTitle, StringComparison.OrdinalIgnoreCase);
	}
}
