using Android.Content;
using Android.Graphics;
using Android.Views;

namespace TacomaAlarm.AndroidApp.UI;

/// <summary>
/// Fondo ambiental estilo NovaDomos (#050b18) con tres halos difusos (cyan, ámbar y violeta).
/// </summary>
public sealed class NovaBackgroundView : View
{
    private readonly Paint _paint = new(PaintFlags.AntiAlias);

    public NovaBackgroundView(Context context) : base(context)
    {
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);

        float w = Width;
        float h = Height;
        if (w <= 0 || h <= 0)
        {
            return;
        }

        // Base #050b18 -> #0b1121
        _paint.Reset();
        _paint.AntiAlias = true;
        _paint.SetStyle(Paint.Style.Fill);
        _paint.SetShader(new LinearGradient(
            0f, 0f, 0f, h,
            new int[] { UiHelpers.BgBase, UiHelpers.BgMain, UiHelpers.BgBase },
            new float[] { 0f, 0.55f, 1f },
            Shader.TileMode.Clamp!));
        canvas.DrawRect(0f, 0f, w, h, _paint);

        // Blob 1 (cyan #38bdf8 superior izquierda)
        DrawBlob(canvas, w * 0.14f, h * 0.12f, Math.Max(w, h) * 0.42f, Color.Rgb(56, 189, 248), 58);

        // Blob 2 (amarillo suave #ffeb3b derecha medio)
        DrawBlob(canvas, w * 0.88f, h * 0.44f, Math.Max(w, h) * 0.36f, Color.Rgb(255, 235, 59), 34);

        // Blob 3 (índigo #818cf8 inferior izquierda)
        DrawBlob(canvas, w * 0.25f, h * 0.86f, Math.Max(w, h) * 0.45f, Color.Rgb(129, 140, 248), 52);

        _paint.SetShader(null);
    }

    private void DrawBlob(Canvas canvas, float cx, float cy, float radius, Color color, int centerAlpha)
    {
        _paint.SetShader(new RadialGradient(
            cx, cy, radius,
            new int[]
            {
                Color.Argb(centerAlpha, color.R, color.G, color.B),
                Color.Argb(centerAlpha / 3, color.R, color.G, color.B),
                Color.Transparent,
            },
            new float[] { 0f, 0.48f, 1f },
            Shader.TileMode.Clamp!));
        canvas.DrawCircle(cx, cy, radius, _paint);
    }
}
