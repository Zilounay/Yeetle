namespace Yeetle.Application.Onboarding;

// Which parts of the first-time experience (#103) are on. Not consts, so the code turned off still
// compiles without unreachable-code warnings.
public static class OnboardingSwitch
{
    // The slideshow at first start (#107): paused (ZiL, 2026-12-04), hidden but kept. Until it is back, a new
    // library gets every starter game and the stats question comes as a dialog at startup.
    public static readonly bool Setup = false;

    // The intro tips (#108, #109) and "Replay the intro": off (ZiL, 2026-12-02), code kept.
    public static readonly bool Tips = false;
}
