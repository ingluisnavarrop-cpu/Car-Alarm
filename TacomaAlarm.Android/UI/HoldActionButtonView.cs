using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Views.Animations;
using TacomaAlarm.AndroidApp.Core;

namespace TacomaAlarm.AndroidApp.UI;

public enum ButtonIconKind
{
    Lock,
    Unlock,
    Mute,
    Panic,
    Tailbox,
    SilentLock,
    SilentUnlock,
    ShieldOff,
    DoorOff,
    Valet,
    Search,
    DoubleUnlock,
    Channel2,
}

/// <summary>
/// Tarjeta estilo NovaDomos .glass-card con ícono vectorial, badge de botón físico opcional y barra de progreso Hold.
/// </summary>
public sealed class HoldActionButtonView : View
{
    private const int HoldDurationMs = 600;

    private readonly Paint _paint = new(PaintFlags.AntiAlias);
    private readonly ButtonIconKind _iconKind;
    private readonly Color _accentColor;
    private readonly string _title;
    private readonly string _subtitle;
    private readonly bool _requireHold;
    private readonly string? _badgeText;

    private float _holdProgress;
    private float _pressScale = 1f;
    private bool _isPressed;
    private bool _holdTriggered;
    private bool _isActiveHighlight;
    private ValueAnimator? _holdAnimator;

    public event EventHandler? ActionTriggered;

    public HoldActionButtonView(
        Context context,
        ButtonIconKind iconKind,
        Color accentColor,
        string title,
        string subtitle,
        bool requireHold,
        string? badgeText = null) : base(context)
    {
        _iconKind = iconKind;
        _accentColor = accentColor;
        _title = title;
        _subtitle = subtitle;
        _requireHold = requireHold;
        _badgeText = badgeText;

        Clickable = true;
        Focusable = true;
    }

    public void SetActiveHighlight(bool active)
    {
        if (_isActiveHighlight == active)
        {
            return;
        }
        _isActiveHighlight = active;
        Invalidate();
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null || !Enabled)
        {
            return false;
        }

        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                _isPressed = true;
                _holdTriggered = false;
                _pressScale = 0.965f;
                if (_requireHold)
                {
                    StartHoldAnimation();
                }
                else
                {
                    Invalidate();
                }
                return true;

            case MotionEventActions.Move:
                if (_isPressed && !IsInside(e.GetX(), e.GetY()))
                {
                    CancelTouch();
                }
                return true;

            case MotionEventActions.Up:
                if (_isPressed)
                {
                    bool wasInside = IsInside(e.GetX(), e.GetY());
                    if (!_requireHold && wasInside)
                    {
                        EndVisualPress();
                        ActionTriggered?.Invoke(this, EventArgs.Empty);
                    }
                    else
                    {
                        CancelTouch();
                    }
                }
                return true;

            case MotionEventActions.Cancel:
                CancelTouch();
                return true;
        }

        return base.OnTouchEvent(e);
    }

    private bool IsInside(float x, float y) => x >= -16f && y >= -16f && x <= Width + 16f && y <= Height + 16f;

    private void StartHoldAnimation()
    {
        _holdAnimator?.Cancel();
        _holdProgress = 0f;

        var anim = ValueAnimator.OfFloat(0f, 1f)!;
        anim.SetDuration(HoldDurationMs);
        anim.SetInterpolator(new LinearInterpolator());
        anim.Update += (_, e) =>
        {
            _holdProgress = (float)e.Animation!.AnimatedValue!;
            Invalidate();
        };
        anim.AnimationEnd += (_, _) =>
        {
            if (_isPressed && !_holdTriggered && _holdProgress >= 0.99f)
            {
                _holdTriggered = true;
                _holdProgress = 0f;
                _isPressed = false;
                _pressScale = 1f;
                FeedbackHelper.TriggerHaptic(Context!, FeedbackPattern.HoldTick);
                Invalidate();
                ActionTriggered?.Invoke(this, EventArgs.Empty);
            }
        };
        _holdAnimator = anim;
        anim.Start();
    }

    private void EndVisualPress()
    {
        _isPressed = false;
        _pressScale = 1f;
        _holdProgress = 0f;
        Invalidate();
    }

    private void CancelTouch()
    {
        _holdAnimator?.Cancel();
        _holdAnimator = null;
        _isPressed = false;
        _holdTriggered = false;
        _holdProgress = 0f;
        _pressScale = 1f;
        Invalidate();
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

        float dp = Resources!.DisplayMetrics!.Density;
        float corner = 18f * dp;

        canvas.Save();
        canvas.Scale(_pressScale, _pressScale, w * 0.5f, h * 0.5f);

        var rect = new RectF(1.25f * dp, 1.25f * dp, w - 1.25f * dp, h - 1.25f * dp);

        // Fondo glass card NovaDomos
        _paint.Reset();
        _paint.AntiAlias = true;
        _paint.SetStyle(Paint.Style.Fill);
        if (_isPressed)
        {
            _paint.Color = Color.Argb(68, _accentColor.R, _accentColor.G, _accentColor.B);
        }
        else if (_isActiveHighlight)
        {
            _paint.Color = Color.Argb(44, _accentColor.R, _accentColor.G, _accentColor.B);
        }
        else
        {
            _paint.Color = UiHelpers.CardGlass;
        }
        canvas.DrawRoundRect(rect, corner, corner, _paint);

        // Borde sutil glass o borde iluminado activo
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = (_isPressed || _isActiveHighlight) ? 1.6f * dp : 1f * dp;
        _paint.Color = (_isPressed || _isActiveHighlight)
            ? Color.Argb(220, _accentColor.R, _accentColor.G, _accentColor.B)
            : UiHelpers.CardBorder;
        canvas.DrawRoundRect(rect, corner, corner, _paint);

        // Badge técnico superior derecho (.badge-hw)
        if (!string.IsNullOrWhiteSpace(_badgeText))
        {
            _paint.Reset();
            _paint.AntiAlias = true;
            _paint.SetTypeface(UiHelpers.FontMono);
            _paint.TextSize = 9.5f * dp;
            float badgeTextW = _paint.MeasureText(_badgeText);
            float padX = 6f * dp;
            float badgeW = badgeTextW + padX * 2f;
            float badgeH = 16f * dp;
            float bx2 = w - 9f * dp;
            float bx1 = bx2 - badgeW;
            float by1 = 8f * dp;
            float by2 = by1 + badgeH;

            var badgeRect = new RectF(bx1, by1, bx2, by2);
            _paint.SetStyle(Paint.Style.Fill);
            _paint.Color = Color.Argb(24, _accentColor.R, _accentColor.G, _accentColor.B);
            canvas.DrawRoundRect(badgeRect, 6f * dp, 6f * dp, _paint);

            _paint.SetStyle(Paint.Style.Stroke);
            _paint.StrokeWidth = 0.9f * dp;
            _paint.Color = Color.Argb(75, _accentColor.R, _accentColor.G, _accentColor.B);
            canvas.DrawRoundRect(badgeRect, 6f * dp, 6f * dp, _paint);

            _paint.SetStyle(Paint.Style.Fill);
            _paint.TextAlign = Paint.Align.Center;
            _paint.Color = Color.Argb(230, _accentColor.R, _accentColor.G, _accentColor.B);
            Paint.FontMetrics fm = _paint.GetFontMetrics()!;
            float textY = (by1 + by2) * 0.5f - (fm.Ascent + fm.Descent) * 0.5f;
            canvas.DrawText(_badgeText, (bx1 + bx2) * 0.5f, textY, _paint);
        }

        // Círculo del ícono (.device-icon-circle)
        float cx = w * 0.5f;
        float iconRadius = Math.Min(w, h) * 0.165f;
        float cy = h * 0.36f;

        _paint.Reset();
        _paint.AntiAlias = true;
        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = Color.Argb(36, _accentColor.R, _accentColor.G, _accentColor.B);
        canvas.DrawCircle(cx, cy, iconRadius * 1.45f, _paint);

        // Anillo de progreso si RequireHold y está presionado
        if (_requireHold && _holdProgress > 0.01f)
        {
            _paint.SetStyle(Paint.Style.Stroke);
            _paint.StrokeCap = Paint.Cap.Round;
            _paint.StrokeWidth = 3f * dp;
            _paint.Color = _accentColor;
            float ringR = iconRadius * 1.56f;
            canvas.DrawArc(
                new RectF(cx - ringR, cy - ringR, cx + ringR, cy + ringR),
                -90f,
                360f * _holdProgress,
                false,
                _paint);
        }

        DrawIcon(canvas, cx, cy, iconRadius * 0.90f, dp);

        // Título (tipografía explícita sans-serif Bold)
        _paint.Reset();
        _paint.AntiAlias = true;
        _paint.SetTypeface(UiHelpers.FontBold);
        _paint.TextAlign = Paint.Align.Center;
        _paint.TextSize = 14f * dp;
        _paint.Color = UiHelpers.TextPrimary;
        canvas.DrawText(_title, cx, h * 0.72f, _paint);

        // Subtítulo (tipografía explícita sans-serif Regular)
        string subText = (_requireHold && _isPressed && !_holdTriggered) ? "Mantén..." : _subtitle;
        _paint.SetTypeface(UiHelpers.FontRegular);
        _paint.TextSize = 11f * dp;
        _paint.Color = (_requireHold && _isPressed) ? _accentColor : UiHelpers.TextSecondary;
        canvas.DrawText(subText, cx, h * 0.87f, _paint);

        // Barra inferior sutil en Hold
        if (_requireHold && _holdProgress > 0.01f)
        {
            _paint.SetStyle(Paint.Style.Fill);
            _paint.Color = _accentColor;
            float barW = (w - 32f * dp) * _holdProgress;
            canvas.DrawRoundRect(
                new RectF(16f * dp, h - 6f * dp, 16f * dp + barW, h - 3.2f * dp),
                2f * dp,
                2f * dp,
                _paint);
        }

        canvas.Restore();
    }

    private void DrawIcon(Canvas canvas, float cx, float cy, float r, float dp)
    {
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeCap = Paint.Cap.Round;
        _paint.StrokeJoin = Paint.Join.Round;
        _paint.StrokeWidth = 2.1f * dp;
        _paint.Color = _accentColor;

        switch (_iconKind)
        {
            case ButtonIconKind.Lock:
            case ButtonIconKind.SilentLock:
            {
                var body = new RectF(cx - r * 0.72f, cy - r * 0.1f, cx + r * 0.72f, cy + r * 0.82f);
                canvas.DrawRoundRect(body, 2.5f * dp, 2.5f * dp, _paint);
                canvas.DrawArc(new RectF(cx - r * 0.46f, cy - r * 0.82f, cx + r * 0.46f, cy + r * 0.1f), 180f, 180f, false, _paint);
                if (_iconKind == ButtonIconKind.SilentLock)
                {
                    canvas.DrawLine(cx - r * 0.85f, cy - r * 0.65f, cx + r * 0.85f, cy + r * 0.65f, _paint);
                }
                else
                {
                    canvas.DrawLine(cx, cy + r * 0.25f, cx, cy + r * 0.52f, _paint);
                }
                break;
            }
            case ButtonIconKind.Unlock:
            case ButtonIconKind.SilentUnlock:
            case ButtonIconKind.DoubleUnlock:
            {
                var body = new RectF(cx - r * 0.72f, cy - r * 0.1f, cx + r * 0.72f, cy + r * 0.82f);
                canvas.DrawRoundRect(body, 2.5f * dp, 2.5f * dp, _paint);
                canvas.DrawArc(new RectF(cx - r * 0.22f, cy - r * 0.9f, cx + r * 0.7f, cy + r * 0.02f), 195f, 165f, false, _paint);
                canvas.DrawLine(cx - r * 0.22f, cy - r * 0.44f, cx - r * 0.22f, cy - r * 0.1f, _paint);
                if (_iconKind == ButtonIconKind.DoubleUnlock)
                {
                    canvas.DrawLine(cx - r * 0.25f, cy + r * 0.36f, cx + r * 0.25f, cy + r * 0.36f, _paint);
                    canvas.DrawLine(cx, cy + r * 0.16f, cx, cy + r * 0.56f, _paint);
                }
                else if (_iconKind == ButtonIconKind.SilentUnlock)
                {
                    canvas.DrawLine(cx - r * 0.85f, cy - r * 0.65f, cx + r * 0.85f, cy + r * 0.65f, _paint);
                }
                break;
            }
            case ButtonIconKind.Mute:
            {
                var path = new Android.Graphics.Path();
                path.MoveTo(cx - r * 0.65f, cy - r * 0.25f);
                path.LineTo(cx - r * 0.3f, cy - r * 0.25f);
                path.LineTo(cx + r * 0.15f, cy - r * 0.65f);
                path.LineTo(cx + r * 0.15f, cy + r * 0.65f);
                path.LineTo(cx - r * 0.3f, cy + r * 0.25f);
                path.LineTo(cx - r * 0.65f, cy + r * 0.25f);
                path.Close();
                canvas.DrawPath(path, _paint);
                canvas.DrawLine(cx + r * 0.38f, cy - r * 0.28f, cx + r * 0.78f, cy + r * 0.28f, _paint);
                canvas.DrawLine(cx + r * 0.78f, cy - r * 0.28f, cx + r * 0.38f, cy + r * 0.28f, _paint);
                break;
            }
            case ButtonIconKind.Panic:
            {
                var tri = new Android.Graphics.Path();
                tri.MoveTo(cx, cy - r * 0.75f);
                tri.LineTo(cx + r * 0.78f, cy + r * 0.65f);
                tri.LineTo(cx - r * 0.78f, cy + r * 0.65f);
                tri.Close();
                canvas.DrawPath(tri, _paint);
                canvas.DrawLine(cx, cy - r * 0.22f, cx, cy + r * 0.22f, _paint);
                canvas.DrawPoint(cx, cy + r * 0.42f, _paint);
                break;
            }
            case ButtonIconKind.Tailbox:
            case ButtonIconKind.Channel2:
            {
                var rect = new RectF(cx - r * 0.75f, cy - r * 0.2f, cx + r * 0.75f, cy + r * 0.65f);
                canvas.DrawRoundRect(rect, 2f * dp, 2f * dp, _paint);
                canvas.DrawLine(cx - r * 0.5f, cy - r * 0.2f, cx - r * 0.85f, cy - r * 0.72f, _paint);
                canvas.DrawLine(cx, cy - r * 0.68f, cx, cy - r * 0.38f, _paint);
                break;
            }
            case ButtonIconKind.ShieldOff:
            {
                var shield = new Android.Graphics.Path();
                shield.MoveTo(cx, cy - r * 0.8f);
                shield.LineTo(cx + r * 0.7f, cy - r * 0.45f);
                shield.LineTo(cx + r * 0.55f, cy + r * 0.35f);
                shield.LineTo(cx, cy + r * 0.82f);
                shield.LineTo(cx - r * 0.55f, cy + r * 0.35f);
                shield.LineTo(cx - r * 0.7f, cy - r * 0.45f);
                shield.Close();
                canvas.DrawPath(shield, _paint);
                canvas.DrawLine(cx - r * 0.68f, cy - r * 0.65f, cx + r * 0.68f, cy + r * 0.65f, _paint);
                break;
            }
            case ButtonIconKind.DoorOff:
            {
                var door = new RectF(cx - r * 0.52f, cy - r * 0.78f, cx + r * 0.52f, cy + r * 0.78f);
                canvas.DrawRoundRect(door, 2f * dp, 2f * dp, _paint);
                canvas.DrawCircle(cx + r * 0.26f, cy + r * 0.04f, r * 0.1f, _paint);
                canvas.DrawLine(cx - r * 0.75f, cy - r * 0.65f, cx + r * 0.75f, cy + r * 0.65f, _paint);
                break;
            }
            case ButtonIconKind.Valet:
            {
                canvas.DrawCircle(cx - r * 0.28f, cy - r * 0.22f, r * 0.38f, _paint);
                canvas.DrawLine(cx, cy + r * 0.04f, cx + r * 0.72f, cy + r * 0.72f, _paint);
                canvas.DrawLine(cx + r * 0.42f, cy + r * 0.42f, cx + r * 0.62f, cy + r * 0.22f, _paint);
                canvas.DrawLine(cx + r * 0.58f, cy + r * 0.58f, cx + r * 0.78f, cy + r * 0.38f, _paint);
                break;
            }
            case ButtonIconKind.Search:
            {
                canvas.DrawCircle(cx - r * 0.12f, cy - r * 0.12f, r * 0.56f, _paint);
                canvas.DrawLine(cx + r * 0.28f, cy + r * 0.28f, cx + r * 0.76f, cy + r * 0.76f, _paint);
                break;
            }
        }
    }
}
