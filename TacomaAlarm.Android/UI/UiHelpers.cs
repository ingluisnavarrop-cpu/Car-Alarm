using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Util;
using Android.Views;
using Android.Widget;

namespace TacomaAlarm.AndroidApp.UI;

/// <summary>
/// Tokens visuales estilo NovaDomos, tipografías explícitas (inmunes a fuentes del sistema)
/// y utilidades Edge-to-Edge para Android 15/16.
/// </summary>
public static class UiHelpers
{
    // Paleta NovaDomos
    public static readonly Color BgBase = Color.Rgb(5, 11, 24);              // #050b18
    public static readonly Color BgMain = Color.Rgb(11, 17, 33);             // #0b1121
    public static readonly Color BgHeader = Color.Argb(236, 30, 41, 59);     // #1e293b
    public static readonly Color BgBottomNav = Color.Argb(245, 15, 23, 42);  // #0f172a
    public static readonly Color CardGlass = Color.Argb(165, 30, 41, 59);    // rgba(30,41,59,0.65)
    public static readonly Color CardElevated = Color.Argb(215, 17, 24, 39); // #111827
    public static readonly Color CardBorder = Color.Argb(38, 255, 255, 255); // rgba(255,255,255,0.15)

    public static readonly Color AccentCyan = Color.Rgb(56, 189, 248);       // #38bdf8
    public static readonly Color AccentEmerald = Color.Rgb(16, 185, 129);    // #10b981
    public static readonly Color AccentDanger = Color.Rgb(239, 68, 68);      // #ef4444
    public static readonly Color AccentAmber = Color.Rgb(245, 158, 11);      // #f59e0b
    public static readonly Color AccentViolet = Color.Rgb(167, 139, 250);    // #a78bfa
    public static readonly Color AccentPurple = Color.Rgb(124, 58, 237);     // #7c3aed

    public static readonly Color TextPrimary = Color.Rgb(248, 250, 252);     // #f8fafc
    public static readonly Color TextSecondary = Color.Rgb(148, 163, 184);   // #94a3b8
    public static readonly Color TextMuted = Color.Rgb(100, 116, 139);       // #64748b

    // Tipografías explícitas para evitar sustitución por fuente personalizada de Samsung One UI
    public static readonly Typeface FontRegular = Typeface.Create("sans-serif", TypefaceStyle.Normal)!;
    public static readonly Typeface FontMedium = Typeface.Create("sans-serif-medium", TypefaceStyle.Normal)!;
    public static readonly Typeface FontBold = Typeface.Create("sans-serif", TypefaceStyle.Bold)!;
    public static readonly Typeface FontMono = Typeface.Create("monospace", TypefaceStyle.Normal)!;

    public static int Dp(Context context, float dp) =>
        (int)MathF.Round(dp * context.Resources!.DisplayMetrics!.Density);

    public static GradientDrawable CreateRoundedCard(
        Color fillColor,
        Color strokeColor,
        float cornerDp,
        Context context,
        float strokeWidthDp = 1f)
    {
        var drawable = new GradientDrawable();
        drawable.SetShape(ShapeType.Rectangle);
        drawable.SetColor(fillColor);
        drawable.SetStroke(Math.Max(1, Dp(context, strokeWidthDp)), strokeColor);
        drawable.SetCornerRadius(Dp(context, cornerDp));
        return drawable;
    }

    public static GradientDrawable CreateGlassCard(Context context, Color? borderColor = null, float cornerDp = 18f) =>
        CreateRoundedCard(CardGlass, borderColor ?? CardBorder, cornerDp, context, 1f);

    public static GradientDrawable CreatePillDrawable(Color fillColor, Color strokeColor, Context context, float strokeWidthDp = 1f) =>
        CreateRoundedCard(fillColor, strokeColor, 999f, context, strokeWidthDp);

    public static TextView CreateText(
        Context context,
        string text,
        float spSize,
        Color color,
        Typeface? typeface = null)
    {
        var tv = new TextView(context)
        {
            Text = text,
            Typeface = typeface ?? FontRegular,
        };
        tv.SetTextSize(ComplexUnitType.Sp, spSize);
        tv.SetTextColor(color);
        return tv;
    }

    public static TextView CreateSectionHeading(Context context, string text)
    {
        var tv = CreateText(context, text.ToUpperInvariant(), 11.5f, TextSecondary, FontBold);
        tv.LetterSpacing = 0.08f;
        return tv;
    }

    public static TextView CreateHardwareBadge(Context context, string text, Color? accent = null)
    {
        Color tint = accent ?? AccentCyan;
        var tv = CreateText(context, text, 10.5f, tint, FontMono);
        tv.SetPadding(Dp(context, 8), Dp(context, 3), Dp(context, 8), Dp(context, 3));
        tv.Background = CreateRoundedCard(
            Color.Argb(24, tint.R, tint.G, tint.B),
            Color.Argb(72, tint.R, tint.G, tint.B),
            8f,
            context,
            1f);
        return tv;
    }

    public static void StyleNovaSwitch(Context context, Switch sw)
    {
        sw.ShowText = false;
        sw.ThumbTintList = null;
        sw.TrackTintList = null;
        sw.SwitchMinWidth = Dp(context, 50);
        sw.SetPadding(0, 0, 0, 0);

        var trackChecked = new GradientDrawable();
        trackChecked.SetShape(ShapeType.Rectangle);
        trackChecked.SetCornerRadius(Dp(context, 14));
        trackChecked.SetSize(Dp(context, 50), Dp(context, 28));
        trackChecked.SetColor(AccentCyan);
        trackChecked.SetStroke(Math.Max(1, Dp(context, 1f)), Color.Rgb(125, 211, 252));

        var trackOff = new GradientDrawable();
        trackOff.SetShape(ShapeType.Rectangle);
        trackOff.SetCornerRadius(Dp(context, 14));
        trackOff.SetSize(Dp(context, 50), Dp(context, 28));
        trackOff.SetColor(Color.Rgb(51, 65, 85));
        trackOff.SetStroke(Math.Max(1, Dp(context, 1.2f)), Color.Rgb(100, 116, 139));

        var track = new StateListDrawable();
        track.AddState(new[] { global::Android.Resource.Attribute.StateChecked }, trackChecked);
        track.AddState(Array.Empty<int>(), trackOff);

        var thumbChecked = new GradientDrawable();
        thumbChecked.SetShape(ShapeType.Oval);
        thumbChecked.SetSize(Dp(context, 24), Dp(context, 24));
        thumbChecked.SetColor(TextPrimary);
        thumbChecked.SetStroke(Dp(context, 2.5f), AccentCyan);

        var thumbOff = new GradientDrawable();
        thumbOff.SetShape(ShapeType.Oval);
        thumbOff.SetSize(Dp(context, 24), Dp(context, 24));
        thumbOff.SetColor(Color.Rgb(203, 213, 225));
        thumbOff.SetStroke(Dp(context, 2.5f), Color.Rgb(51, 65, 85));

        var thumb = new StateListDrawable();
        thumb.AddState(new[] { global::Android.Resource.Attribute.StateChecked }, thumbChecked);
        thumb.AddState(Array.Empty<int>(), thumbOff);

        sw.TrackDrawable = track;
        sw.ThumbDrawable = thumb;
    }

    public static void ConfigureEdgeToEdge(Activity activity, View rootView, int basePaddingDp = 16)
    {
        ConfigureEdgeToEdgeSplit(activity, rootView, null, basePaddingDp, basePaddingDp, basePaddingDp);
    }

    public static void ConfigureEdgeToEdgeSplit(
        Activity activity,
        View topBarView,
        View? bottomNavView,
        int horizontalBaseDp = 16,
        int topBaseDp = 10,
        int bottomBaseDp = 8)
    {
        Window? window = activity.Window;
        if (window is not null && OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(35))
            {
#pragma warning disable CA1422
                window.SetDecorFitsSystemWindows(false);
#pragma warning restore CA1422
            }
            window.InsetsController?.SetSystemBarsAppearance(
                0,
                (int)(WindowInsetsControllerAppearance.LightStatusBars | WindowInsetsControllerAppearance.LightNavigationBars));
        }

        int hPx = Dp(activity, horizontalBaseDp);
        int tPx = Dp(activity, topBaseDp);
        int bPx = Dp(activity, bottomBaseDp);

        topBarView.SetOnApplyWindowInsetsListener(new SplitInsetsListener(topBarView, bottomNavView, hPx, tPx, bPx));
        topBarView.RequestApplyInsets();
    }

    private sealed class SplitInsetsListener : Java.Lang.Object, View.IOnApplyWindowInsetsListener
    {
        private readonly View _topView;
        private readonly View? _bottomView;
        private readonly int _hPx;
        private readonly int _tPx;
        private readonly int _bPx;

        public SplitInsetsListener(View topView, View? bottomView, int hPx, int tPx, int bPx)
        {
            _topView = topView;
            _bottomView = bottomView;
            _hPx = hPx;
            _tPx = tPx;
            _bPx = bPx;
        }

        public WindowInsets OnApplyWindowInsets(View? v, WindowInsets? insets)
        {
            if (v is null || insets is null)
            {
                return insets!;
            }

            int left;
            int top;
            int right;
            int bottom;

            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                Insets bars = insets.GetInsets(WindowInsets.Type.SystemBars())!;
                left = bars.Left;
                top = bars.Top;
                right = bars.Right;
                bottom = bars.Bottom;
            }
            else
            {
#pragma warning disable CA1422
                left = insets.SystemWindowInsetLeft;
                top = insets.SystemWindowInsetTop;
                right = insets.SystemWindowInsetRight;
                bottom = insets.SystemWindowInsetBottom;
#pragma warning restore CA1422
            }

            if (_bottomView is not null)
            {
                _topView.SetPadding(_hPx + left, _tPx + top, _hPx + right, _tPx);
                _bottomView.SetPadding(left, _bPx, right, _bPx + bottom);
            }
            else
            {
                _topView.SetPadding(_hPx + left, _tPx + top, _hPx + right, _bPx + bottom);
            }

            return insets;
        }
    }
}
