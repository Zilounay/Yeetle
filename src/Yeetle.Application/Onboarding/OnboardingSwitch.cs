namespace Yeetle.Application.Onboarding;

// Which parts of the first-time experience (#103) are on. Not consts, so the code turned off still
// compiles without unreachable-code warnings.
public static class OnboardingSwitch
{
    // The slideshow at first start (#107), on since 2026-12-03.
    public static readonly bool Setup = true;

    // The intro tips (#108, #109) and "Replay the intro": off (ZiL, 2026-12-02), code kept.
    public static readonly bool Tips = false;
}
