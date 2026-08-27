namespace SmartFnKeys
{
	/// <summary>
	/// One rule considered during rule-lookup, with whether its Title matched the window title.
	/// Used with JsonSourceGenerator for trimmed/AOT-compatible serialization.
	/// </summary>
	public record RuleCandidate(string? Title, bool IsRuleActive, bool IsFnActive, bool TitleMatched);
}
