using Avalonia.Animation;
using Avalonia.Animation.Easings;

namespace ED.Assistant.Presentation.Controls;

/// <summary>
/// Shows or hides its child with a smooth height and opacity change (the sidebar groups).
/// <para>
/// Only <see cref="Progress"/> is animated: the panel reports that share of the child's height, so the
/// child itself is measured once per change, not re-laid-out every frame, and it is clipped rather than
/// squeezed. Fully closed, the child is hidden: it costs no layout, rendering or hit testing.
/// </para>
/// </summary>
public class CollapsiblePanel : Decorator
{
	/// <summary>The design's 180–220 ms.</summary>
	public static readonly TimeSpan AnimationDuration = TimeSpan.FromMilliseconds(200);

	public static readonly StyledProperty<bool> IsExpandedProperty =
		AvaloniaProperty.Register<CollapsiblePanel, bool>(nameof(IsExpanded));

	/// <summary>0 = closed … 1 = open; follows <see cref="IsExpanded"/> through a transition.</summary>
	public static readonly StyledProperty<double> ProgressProperty =
		AvaloniaProperty.Register<CollapsiblePanel, double>(nameof(Progress));

	static CollapsiblePanel()
	{
		AffectsMeasure<CollapsiblePanel>(ProgressProperty);
		ClipToBoundsProperty.OverrideDefaultValue<CollapsiblePanel>(true);
	}

	public CollapsiblePanel()
	{
		// Transitions only run once the panel is on screen: the first state is applied at once
		Transitions =
		[
			new DoubleTransition { Property = ProgressProperty, Duration = AnimationDuration, Easing = new CubicEaseOut() }
		];
	}

	public bool IsExpanded
	{
		get => GetValue(IsExpandedProperty);
		set => SetValue(IsExpandedProperty, value);
	}

	public double Progress
	{
		get => GetValue(ProgressProperty);
		set => SetValue(ProgressProperty, value);
	}

	/// <summary>The <see cref="Progress"/> an open / closed panel settles at.</summary>
	public static double ProgressFor(bool isExpanded) => isExpanded ? 1d : 0d;

	/// <summary>The height shown for a child of <paramref name="fullHeight"/> at <paramref name="progress"/>.</summary>
	public static double VisibleHeight(double fullHeight, double progress)
		=> fullHeight * Math.Clamp(double.IsNaN(progress) ? 0 : progress, 0, 1);

	protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
	{
		base.OnPropertyChanged(change);

		if (change.Property == IsExpandedProperty)
		{
			// A local value, not SetCurrentValue: during a transition the "current" value would be written at
			// the animation's priority, and when the transition ends the panel would fall back to the old state
			Progress = ProgressFor(IsExpanded);
		}
		else if (change.Property == ProgressProperty || change.Property == ChildProperty)
		{
			var progress = Progress;
			Opacity = Math.Clamp(progress, 0, 1);
			if (Child is { } child)
				child.IsVisible = progress > 0;
		}
	}

	protected override Size MeasureOverride(Size availableSize)
	{
		if (Child is not { IsVisible: true } child)
			return default;

		child.Measure(availableSize.WithHeight(double.PositiveInfinity));
		var desired = child.DesiredSize;
		return new Size(desired.Width, VisibleHeight(desired.Height, Progress));
	}

	protected override Size ArrangeOverride(Size finalSize)
	{
		// The child keeps its full height; the part below the panel is clipped
		if (Child is { IsVisible: true } child)
			child.Arrange(new Rect(0, 0, finalSize.Width, child.DesiredSize.Height));

		return finalSize;
	}
}
