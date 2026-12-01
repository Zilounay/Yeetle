namespace Yeetle.Application.Onboarding;

// The first-time experience (#103) is turned off for now (ZiL, 2026-12-02): no setup window, no
// intro tips, no "Replay the intro". The code stays; set this to true to bring it all back. Not a
// const, so the code it turns off still compiles without unreachable-code warnings.
public static class OnboardingSwitch
{
    public static readonly bool Enabled = false;
}
