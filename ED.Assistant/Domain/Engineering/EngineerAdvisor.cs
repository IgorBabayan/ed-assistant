namespace ED.Assistant.Domain.Engineering;

/// <summary>Where a goal of the shopping list can be crafted: "Ready at Felicity Farseer (Deciat)".</summary>
/// <param name="IsReady">An unlocked engineer takes it to the goal's grade now.</param>
public sealed record EngineerAdvice(string Text, bool IsReady)
{
	public static EngineerAdvice None { get; } = new(string.Empty, false);
}

/// <summary>
/// Matches the Engineering page's goals with the engineers: who engineers the blueprint to the
/// goal's grade, and which of them the commander has unlocked far enough.
/// </summary>
public static class EngineerAdvisor
{
	/// <summary>Names shown before "+2 more".</summary>
	internal const int MaxNames = 3;

	public static EngineerAdvice For(EngineeringGoal goal, EngineerRoster roster)
	{
		// An experimental effect needs an engineer of the module; a grade needs one who goes that high
		var grade = goal.Experimental is null ? Math.Max(1, goal.Grade) : 1;
		var capable = (goal.Experimental is null
				? EngineerCatalog.For(goal.Module, goal.Blueprint)
				: OfModule(goal.Module))
			.Where(e => e.MaxGrade >= grade)
			.ToArray();
		if (capable.Length == 0)
			return EngineerAdvice.None;

		if (!roster.IsKnown)
			return new EngineerAdvice("Engineers: " + Names(capable, withSystem: false), false);

		var ready = capable.Where(e => roster.Find(e.Engineer)?.GradeFor(e.MaxGrade) >= grade).ToArray();
		if (ready.Length > 0)
			return new EngineerAdvice("Ready at " + Names(ready, withSystem: true), true);

		var unlocked = capable.Where(e => roster.Find(e.Engineer)?.IsUnlocked == true).ToArray();
		return unlocked.Length > 0
			? new EngineerAdvice($"Unlock grade {grade} with " + Names(unlocked, withSystem: false), false)
			: new EngineerAdvice("Not unlocked yet: " + Names(capable, withSystem: false), false);
	}

	/// <summary>Every engineer of the module, at the best grade they take any of its blueprints to.</summary>
	internal static IReadOnlyList<EngineerGrade> OfModule(string module)
	{
		if (EngineeringCatalog.FindModule(module) is not { } found)
			return [];

		var best = new Dictionary<string, int>(StringComparer.Ordinal);
		foreach (var key in found.BlueprintKeys)
		{
			foreach (var (engineer, maxGrade) in EngineerCatalog.For(module, key))
				best[engineer] = Math.Max(best.GetValueOrDefault(engineer), maxGrade);
		}

		return [.. best
			.OrderByDescending(p => p.Value)
			.ThenBy(p => p.Key, StringComparer.Ordinal)
			.Select(p => new EngineerGrade(p.Key, p.Value))];
	}

	private static string Names(IReadOnlyList<EngineerGrade> engineers, bool withSystem)
	{
		var names = engineers.Take(MaxNames).Select(e =>
			withSystem && EngineerCatalog.Find(e.Engineer) is { } known ? $"{e.Engineer} ({known.StarSystem})" : e.Engineer);
		var text = string.Join(", ", names);
		return engineers.Count > MaxNames ? $"{text} +{engineers.Count - MaxNames} more" : text;
	}
}
