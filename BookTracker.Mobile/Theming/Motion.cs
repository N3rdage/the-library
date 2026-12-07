namespace BookTracker.Mobile.Theming;

/// <summary>
/// Element-level entrance motion for the redesign (brief §9). Principle: motion
/// <i>decorates</i> the result, it never gates it — every helper short-circuits
/// to the final visual state instantly when <see cref="Enabled"/> is false, so a
/// fast tap (or a reduced-motion device) still feels instant.
///
/// Shell page push/pop transitions aren't very customisable in MAUI, so these
/// element entrances are the deliberate route. <see cref="Enabled"/> is set once
/// at startup from the Android animator-duration-scale (0 ⇒ reduced motion).
/// </summary>
public static class Motion
{
    public static bool Enabled = true;

    /// <summary>Fade + rise a container in as its data binds. Durations stay in
    /// the 150–220 ms decelerating band.</summary>
    public static Task InAsync(this VisualElement v, uint ms = 190, double rise = 12)
    {
        if (!Enabled) { v.Opacity = 1; v.TranslationY = 0; return Task.CompletedTask; }
        v.Opacity = 0;
        v.TranslationY = rise;
        return Task.WhenAll(
            v.FadeToAsync(1, ms, Easing.CubicOut),
            v.TranslateToAsync(0, 0, ms, Easing.CubicOut));
    }

    /// <summary>Dissolve <paramref name="incoming"/> in over <paramref name="outgoing"/>
    /// (a cover image over its placeholder glyph); the outgoing view is hidden when
    /// the fade ends. Both are left in their final state at once under reduced motion.</summary>
    public static async Task CrossFadeAsync(this VisualElement incoming, VisualElement outgoing, uint ms = 180)
    {
        if (!Enabled)
        {
            incoming.Opacity = 1;
            incoming.IsVisible = true;
            outgoing.IsVisible = false;
            return;
        }
        incoming.Opacity = 0;
        incoming.IsVisible = true;
        await Task.WhenAll(
            incoming.FadeToAsync(1, ms, Easing.CubicOut),
            outgoing.FadeToAsync(0, ms, Easing.CubicOut));
        outgoing.IsVisible = false;
        outgoing.Opacity = 1;
    }

    /// <summary>Fade a row out, then animate its height to 0 so the rows below
    /// slide up. Completes at once under reduced motion.</summary>
    public static async Task CollapseAsync(this VisualElement v, uint fadeMs = 160, uint heightMs = 160)
    {
        if (!Enabled) return;
        await v.FadeToAsync(0, fadeMs, Easing.CubicIn);
        var from = v.Height;
        if (from <= 0) return;
        var done = new TaskCompletionSource();
        new Animation(h => v.HeightRequest = h, from, 0, Easing.CubicIn)
            .Commit(v, "collapse", length: heightMs, finished: (_, _) => done.TrySetResult());
        await done.Task;
    }

    /// <summary>A quick scale pulse — used as the "barcode recognised" cue on the
    /// scan reticle. No-op (and no delay) under reduced motion.</summary>
    public static async Task PulseAsync(this VisualElement v, double scale = 1.06, uint up = 90, uint down = 110)
    {
        if (!Enabled) return;
        await v.ScaleToAsync(scale, up, Easing.CubicOut);
        await v.ScaleToAsync(1.0, down, Easing.CubicIn);
    }
}
