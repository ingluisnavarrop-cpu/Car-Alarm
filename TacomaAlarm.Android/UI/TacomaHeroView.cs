using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Views.Animations;
using TacomaAlarm.AndroidApp.Core;

namespace TacomaAlarm.AndroidApp.UI;

/// <summary>
/// Vista vectorial personalizada de una Toyota Tacoma 1997 (1ra gen) con destello de luces y ondas RF.
/// </summary>
public sealed class TacomaHeroView : View
{
    private readonly Paint _paint = new(PaintFlags.AntiAlias);
    private string _stateName = AlarmStateNames.Unknown;
    private bool _isTransmitting;
    private float _lightIntensity;
    private float _wavePhase;

    private ValueAnimator? _flashAnimator;
    private ValueAnimator? _waveAnimator;

    public TacomaHeroView(Context context) : base(context)
    {
        SetLayerType(LayerType.Software, null);
    }

    public void SetAlarmState(string stateName)
    {
        _stateName = stateName;
        Invalidate();
    }

    public void SetTransmitting(bool transmitting)
    {
        if (_isTransmitting == transmitting)
        {
            return;
        }

        _isTransmitting = transmitting;
        if (transmitting)
        {
            StartWaveLoop();
        }
        else
        {
            _waveAnimator?.Cancel();
            _waveAnimator = null;
            _wavePhase = 0f;
            Invalidate();
        }
    }

    public void TriggerLightFlash(int flashCount, int singleFlashMs = 150)
    {
        _flashAnimator?.Cancel();
        if (flashCount <= 0)
        {
            _lightIntensity = 0f;
            Invalidate();
            return;
        }

        var anim = ValueAnimator.OfFloat(0f, 1f, 0f)!;
        anim.SetDuration(singleFlashMs);
        anim.RepeatCount = flashCount - 1;
        anim.RepeatMode = ValueAnimatorRepeatMode.Restart;
        anim.SetInterpolator(new AccelerateDecelerateInterpolator());
        anim.Update += (_, e) =>
        {
            _lightIntensity = (float)e.Animation!.AnimatedValue!;
            Invalidate();
        };
        anim.AnimationEnd += (_, _) =>
        {
            _lightIntensity = 0f;
            Invalidate();
        };
        _flashAnimator = anim;
        anim.Start();
    }

    private void StartWaveLoop()
    {
        _waveAnimator?.Cancel();
        var anim = ValueAnimator.OfFloat(0f, 1f)!;
        anim.SetDuration(850);
        anim.RepeatCount = ValueAnimator.Infinite;
        anim.SetInterpolator(new LinearInterpolator());
        anim.Update += (_, e) =>
        {
            _wavePhase = (float)e.Animation!.AnimatedValue!;
            Invalidate();
        };
        _waveAnimator = anim;
        anim.Start();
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

        Color auraColor = _stateName switch
        {
            AlarmStateNames.Armed => UiHelpers.AccentDanger,
            AlarmStateNames.Disarmed => UiHelpers.AccentEmerald,
            AlarmStateNames.Muted => UiHelpers.AccentAmber,
            AlarmStateNames.Find => Color.Rgb(255, 170, 0),
            AlarmStateNames.Valet => UiHelpers.AccentViolet,
            _ => UiHelpers.AccentCyan,
        };

        // Escala proporcional centrada para la camioneta (caja diseño 320 x 150)
        float scale = Math.Min(w / 320f, h / 148f);
        float ox = (w - 320f * scale) * 0.5f;
        float oy = (h - 148f * scale) * 0.5f + 6f * scale;

        canvas.Save();
        canvas.Translate(ox, oy);
        canvas.Scale(scale, scale);

        // 1. Aura de estado en el suelo
        _paint.Reset();
        _paint.AntiAlias = true;
        _paint.SetStyle(Paint.Style.Fill);
        int auraAlpha = _isTransmitting ? 88 : 52;
        _paint.SetShader(new RadialGradient(
            160f, 118f, 130f,
            new int[]
            {
                Color.Argb(auraAlpha, auraColor.R, auraColor.G, auraColor.B),
                Color.Argb(18, auraColor.R, auraColor.G, auraColor.B),
                Color.Transparent,
            },
            new float[] { 0f, 0.55f, 1f },
            Shader.TileMode.Clamp!));
        canvas.DrawOval(new RectF(28f, 102f, 292f, 136f), _paint);
        _paint.SetShader(null);

        // 2. Línea sutil de piso metálico
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = 1.3f;
        _paint.Color = Color.Argb(90, 148, 163, 184);
        canvas.DrawLine(20f, 118f, 300f, 118f, _paint);

        // 3. Ondas RF concéntricas al transmitir
        if (_isTransmitting)
        {
            _paint.SetStyle(Paint.Style.Stroke);
            _paint.StrokeCap = Paint.Cap.Round;
            for (int i = 0; i < 3; i++)
            {
                float p = (_wavePhase + i * 0.33f) % 1f;
                float r = 16f + p * 44f;
                int alpha = (int)((1f - p) * 210f);
                _paint.StrokeWidth = 2.4f - p * 1.1f;
                _paint.Color = Color.Argb(alpha, 56, 189, 248);
                canvas.DrawArc(new RectF(172f - r, 46f - r, 172f + r, 46f + r), 220f, 100f, false, _paint);
            }
        }

        // 4. Carrocería Toyota Tacoma 1997 (perfil lateral mirando a la derecha)
        var bodyPath = new Android.Graphics.Path();
        bodyPath.MoveTo(34f, 96f);     // Defensa trasera inferior
        bodyPath.LineTo(34f, 70f);     // Borde trasero caja
        bodyPath.LineTo(126f, 69f);    // Borde superior caja
        bodyPath.LineTo(130f, 66f);    // Separación cabina/caja
        bodyPath.LineTo(143f, 40f);    // Pilar C cabina (ligero ángulo 1ra gen)
        bodyPath.LineTo(205f, 40f);    // Techo recto Tacoma '97
        bodyPath.LineTo(226f, 63f);    // Parabrisas
        bodyPath.LineTo(281f, 67f);    // Cofre
        bodyPath.LineTo(286f, 76f);    // Frente / parrilla
        bodyPath.LineTo(288f, 94f);    // Defensa delantera
        bodyPath.LineTo(265f, 96f);    // Arco rueda delantera inicio
        bodyPath.ArcTo(new RectF(214f, 74f, 264f, 120f), 0f, -180f);
        bodyPath.LineTo(116f, 96f);    // Estribo / chasis central
        bodyPath.ArcTo(new RectF(66f, 74f, 116f, 120f), 0f, -180f);
        bodyPath.Close();

        _paint.SetStyle(Paint.Style.Fill);
        _paint.SetShader(new LinearGradient(
            160f, 38f, 160f, 106f,
            Color.Rgb(58, 72, 92),
            Color.Rgb(24, 32, 44),
            Shader.TileMode.Clamp!));
        canvas.DrawPath(bodyPath, _paint);
        _paint.SetShader(null);

        // Borde metálico carrocería
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = 1.6f;
        _paint.Color = Color.Rgb(125, 145, 170);
        canvas.DrawPath(bodyPath, _paint);

        // Línea de carácter lateral + corte de caja/puerta
        _paint.StrokeWidth = 1.1f;
        _paint.Color = Color.Argb(110, 186, 204, 224);
        canvas.DrawLine(38f, 80f, 280f, 80f, _paint);
        canvas.DrawLine(128f, 68f, 128f, 94f, _paint);
        canvas.DrawLine(146f, 64f, 146f, 95f, _paint);
        canvas.DrawLine(216f, 64f, 212f, 94f, _paint);

        // Manija de puerta
        _paint.StrokeWidth = 2f;
        _paint.Color = Color.Rgb(160, 175, 195);
        canvas.DrawLine(153f, 74f, 163f, 74f, _paint);

        // Ventanas oscuras (cabina + ventanilla trasera extendida)
        _paint.SetStyle(Paint.Style.Fill);
        var windowMain = new Android.Graphics.Path();
        windowMain.MoveTo(164f, 44f);
        windowMain.LineTo(202f, 44f);
        windowMain.LineTo(219f, 62f);
        windowMain.LineTo(164f, 62f);
        windowMain.Close();
        _paint.Color = Color.Rgb(13, 19, 28);
        canvas.DrawPath(windowMain, _paint);

        var windowRear = new Android.Graphics.Path();
        windowRear.MoveTo(146f, 44f);
        windowRear.LineTo(159f, 44f);
        windowRear.LineTo(159f, 62f);
        windowRear.LineTo(137f, 62f);
        windowRear.Close();
        canvas.DrawPath(windowRear, _paint);

        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = 1f;
        _paint.Color = Color.Rgb(90, 108, 132);
        canvas.DrawPath(windowMain, _paint);
        canvas.DrawPath(windowRear, _paint);

        // Defensas / Parachoques cromado-oscuro
        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = Color.Rgb(100, 114, 134);
        canvas.DrawRoundRect(new RectF(27f, 88f, 42f, 96f), 2f, 2f, _paint);
        canvas.DrawRoundRect(new RectF(278f, 88f, 293f, 96f), 2f, 2f, _paint);

        // 5. Llantas y rines de 6 brazos
        DrawWheel(canvas, 91f, 98f, 20f);
        DrawWheel(canvas, 239f, 98f, 20f);

        // 6. Faros, luces laterales (marcadoras) y calaveras
        // Base apagada/tenue + resplandor cuando _lightIntensity > 0
        int glowAlpha = (int)(_lightIntensity * 235f);

        // Faro delantero
        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = _lightIntensity > 0.05f
            ? Color.Argb(255, 255, (int)(225 + 30 * _lightIntensity), 160)
            : Color.Rgb(165, 175, 190);
        canvas.DrawRoundRect(new RectF(278f, 69f, 286f, 77f), 2f, 2f, _paint);

        // Cuarto / direccional lateral delantero (ámbar clásico Tacoma '97)
        _paint.Color = _lightIntensity > 0.05f
            ? Color.Rgb(255, 190, 20)
            : Color.Rgb(165, 105, 15);
        canvas.DrawRoundRect(new RectF(266f, 71f, 276f, 77f), 1.5f, 1.5f, _paint);

        // Luz marcadora lateral de caja / defensa trasera
        _paint.Color = _lightIntensity > 0.05f
            ? Color.Rgb(255, 180, 10)
            : Color.Rgb(145, 90, 15);
        canvas.DrawRoundRect(new RectF(46f, 79f, 54f, 83f), 1.5f, 1.5f, _paint);

        // Calavera trasera
        _paint.Color = _lightIntensity > 0.05f
            ? Color.Rgb(255, 70, 50)
            : Color.Rgb(145, 35, 35);
        canvas.DrawRoundRect(new RectF(34f, 70f, 39f, 83f), 1.5f, 1.5f, _paint);

        if (glowAlpha > 8)
        {
            // Halo de faro delantero
            _paint.SetShader(new RadialGradient(
                284f, 73f, 38f,
                new int[] { Color.Argb(glowAlpha, 255, 220, 120), Color.Transparent },
                null,
                Shader.TileMode.Clamp!));
            canvas.DrawCircle(284f, 73f, 38f, _paint);

            // Halo luz lateral delantera ámbar
            _paint.SetShader(new RadialGradient(
                271f, 74f, 24f,
                new int[] { Color.Argb(glowAlpha, 255, 170, 0), Color.Transparent },
                null,
                Shader.TileMode.Clamp!));
            canvas.DrawCircle(271f, 74f, 24f, _paint);

            // Halo luz lateral trasera + calavera
            _paint.SetShader(new RadialGradient(
                42f, 77f, 28f,
                new int[] { Color.Argb(glowAlpha, 255, 130, 30), Color.Transparent },
                null,
                Shader.TileMode.Clamp!));
            canvas.DrawCircle(42f, 77f, 28f, _paint);
            _paint.SetShader(null);
        }

        canvas.Restore();
    }

    private void DrawWheel(Canvas canvas, float cx, float cy, float radius)
    {
        // Neumático
        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = Color.Rgb(14, 18, 24);
        canvas.DrawCircle(cx, cy, radius, _paint);

        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = 1.6f;
        _paint.Color = Color.Rgb(68, 82, 102);
        canvas.DrawCircle(cx, cy, radius - 1f, _paint);

        // Rin metálico
        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = Color.Rgb(98, 114, 134);
        canvas.DrawCircle(cx, cy, radius * 0.56f, _paint);

        _paint.Color = Color.Rgb(24, 30, 40);
        canvas.DrawCircle(cx, cy, radius * 0.42f, _paint);

        // 6 brazos
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = 2.1f;
        _paint.Color = Color.Rgb(176, 190, 210);
        for (int i = 0; i < 6; i++)
        {
            double angle = i * Math.PI / 3.0;
            float x2 = cx + MathF.Cos((float)angle) * (radius * 0.44f);
            float y2 = cy + MathF.Sin((float)angle) * (radius * 0.44f);
            canvas.DrawLine(cx, cy, x2, y2, _paint);
        }

        // Centro
        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = Color.Rgb(190, 204, 220);
        canvas.DrawCircle(cx, cy, radius * 0.14f, _paint);
    }
}
