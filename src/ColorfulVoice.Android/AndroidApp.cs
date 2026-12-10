using Android.App;
using Avalonia;
using Avalonia.Android;
using TKCode.Arc;
using TKCode.Arc.Mobile;

namespace ColorfulVoice.Android;

/// <summary>Avalonia 12 起，AppBuilder 由 Application 承载，MainActivity 只负责挂 View。</summary>
[Application(Label = "ColorfulVoice")]
public class AndroidApp : AvaloniaAndroidApplication<App>
{
    public AndroidApp(IntPtr javaReference, global::Android.Runtime.JniHandleOwnership transfer)
        : base(javaReference, transfer)
    {
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) =>
        base.CustomizeAppBuilder(builder)
            // Android 不会自动扫描 avares 里的字体，必须显式给默认族与回退，否则中文空白
            .With(AppFonts.Options)
            .UseArc(arc => arc
                .UseArcControls()
                .UseArcMobile()
                .UseArcSpecial()
                .WithTheme(t => t.Appearance(TKCode.Arc.ArcAppearance.System)
                    .Accent(TKCode.Arc.ArcAccentPreset.Neutral)));
}
