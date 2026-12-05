namespace Yeetle.Application.Statistics;

// Where to find and support Yeetle and its maker. Opened in the browser only when clicked.
public static class YeetleLinks
{
    public const string Repository = "https://github.com/Zilounay/Yeetle";

    public const string Issues = Repository + "/issues";
    public const string Releases = Repository + "/releases";

    // The privacy notice (#30): what Yeetle sends, and to whom.
    public const string Privacy = Repository + "/blob/main/docs/PRIVACY.md";

    public const string Email = "sixonetube@gmail.com";
    public const string MailTo = "mailto:" + Email + "?subject=Yeetle";
    public const string PayPal = Email;
    public const string TwitterName = "@sixonezil";
    public const string Twitter = "https://x.com/sixonezil";

    // A rough estimate of the hours spent on Yeetle, testing and thinking included, rounded up. Raised
    // with every pull request (CLAUDE.md, Workflow).
    public const int HoursSpent = 282;

    // Always the newest release's installer (docs/RELEASING.md).
    public const string Download = Repository + "/releases/latest/download/YeetleApp-win-Setup.exe";

    // PayPal's donation page for ZiL's account (#24); the donor picks the amount.
    public const string Donate = "https://www.paypal.com/donate/?business=sixonetube%40gmail.com&item_name=Yeetle&currency_code=EUR";
}
