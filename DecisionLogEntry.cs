using System.Collections.Generic;

namespace SmartFnKeys
{
	/// <summary>
	/// One line of decision-log.jsonl. Fields beyond Ts/EventId/Stage/Message are optional —
	/// only the ones relevant to a given stage are set.
	/// Used with JsonSourceGenerator for trimmed/AOT-compatible serialization.
	/// </summary>
	public record DecisionLogEntry
	{
		public string Ts { get; init; } = "";
		public int EventId { get; init; }
		public string Stage { get; init; } = "";
		public string Message { get; init; } = "";

		public long? Hwnd { get; init; }
		public string? Title { get; init; }
		public string? ClassName { get; init; }
		public string? ProcessName { get; init; }
		public string? Reason { get; init; }
		public string? PreviousTitle { get; init; }
		public bool? CurrentFnLockOn { get; init; }
		public string? RuleTitle { get; init; }
		public bool? IsRuleActive { get; init; }
		public bool? IsFnActive { get; init; }
		public string? MatchedRuleTitle { get; init; }
		public List<RuleCandidate>? Candidates { get; init; }
		public string? ExceptionType { get; init; }
		public string? ExceptionMessage { get; init; }
	}
}
