using Avalonia.Controls;

namespace Yeetle.App.Controls;

// A button for screens that show hundreds of them at once (the Tag Manager's chips). SukiUI and
// the Yeetle theme hold dozens of Button styles, each checked against every button made; this
// button has its own style key, so only the styles written for LightButton apply, and a search
// showing every tag lays out several times faster (#78).
public class LightButton : Button
{
    protected override Type StyleKeyOverride => typeof(LightButton);
}
