using Android.Animation;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Views.Animations;
using TacomaAlarm.AndroidApp.Core;
using Path = Android.Graphics.Path;

namespace TacomaAlarm.AndroidApp.UI;

public enum BleIndicatorState
{
    Ready,
    BluetoothOff,
    PermissionMissing,
}

/// <summary>
/// Control remoto interactivo estilo navaja (switchblade) con carcasa gunmetal + fibra de carbono,
/// indicador Bluetooth izquierdo, 4 botones neón, espadín metálico pivotante y tapa blindada corrediza grabada a láser.
/// </summary>
public sealed class KeyFobView : View
{
    private const float VirtualCenterX = 150f;
    private const float BleBadgeX = 71f;
    private const float BleBadgeY = 238f;
    private const float BleBadgeRadius = 13.5f;
    private const float KeyPivotX = 229f;
    private const float KeyPivotY = 238f;
    private const float KeyReleaseRadius = 14.5f;
    private const float AutoBadgeX = 76f;
    private const float AutoBadgeY = 448f;
    private const float SilentBadgeX = 224f;
    private const float SilentBadgeY = 448f;
    private const float LowerBadgeRadius = 13.5f;
    private const int HoldDurationMs = 600;

    private enum HitZone
    {
        None,
        BleIndicator,
        KeyRelease,
        AutoInductionBtn,
        SilentArmBtn,
        KeyBlade,
        Cover,
        CoverPanelBtn,
        Btn1Lock,
        Btn2Unlock,
        Btn3Action,
        Btn4Panic,
    }

    private readonly Paint _paint = new(PaintFlags.AntiAlias);
    private readonly Paint _glowPaint = new(PaintFlags.AntiAlias);
    private readonly Paint _textPaint = new(PaintFlags.AntiAlias);

    private Bitmap? _carbonBitmap;
    private BitmapShader? _carbonShader;

    private string _stateName = AlarmStateNames.Unknown;
    private BleIndicatorState _bleState = BleIndicatorState.Ready;
    private bool _autoInductionEnabled;
    private bool _isTransmitting;
    private bool _btn3UseTailbox;

    private string _plateVehicle = AlarmPreferences.DefaultPlateVehicle;
    private string _plateYear = AlarmPreferences.DefaultPlateYear;
    private string _plateNumber = AlarmPreferences.DefaultPlateNumber;
    private string _plateColor = AlarmPreferences.DefaultPlateColor;
    private string _plateVin = AlarmPreferences.DefaultPlateVin;
    private string _plateOwner = AlarmPreferences.DefaultPlateOwner;

    private bool _isOpen;
    private float _openProgress;        // 0 = cerrado (tapa cubriendo + zoom), 1 = abierto (tapa abajo + encuadre completo)
    private float _coverProgress;       // 0 = tapa cubriendo bahía, 1 = tapa retraída dentro de carcasa
    private float _bladeAngleProgress;  // 0 = plegada en ranura, 1 = extendida 180° arriba
    private float _wavePhase;
    private float _releaseBtnScale = 1f;
    private float _bleBtnScale = 1f;
    private float _autoBtnScale = 1f;
    private float _silentBtnScale = 1f;
    private float _hintPulse;

    private HitZone _pressedZone = HitZone.None;
    private HitZone _holdingZone = HitZone.None;
    private float _holdProgress;
    private bool _holdTriggered;
    private float _touchStartVx;
    private float _touchStartVy;
    private bool _isDraggingCover;
    private float _dragStartCoverProgress;

    private ValueAnimator? _openAnimator;
    private ValueAnimator? _bladeAnimator;
    private ValueAnimator? _waveAnimator;
    private ValueAnimator? _holdAnimator;
    private ValueAnimator? _hintAnimator;

    public event EventHandler? LockTriggered;
    public event EventHandler? UnlockTriggered;
    public event EventHandler? Button3Triggered;
    public event EventHandler? PanicTriggered;
    public event EventHandler<bool>? CoverStateChanged;
    public event EventHandler? BleIndicatorClicked;
    public event EventHandler? OpenTacomaPanelRequested;
    public event EventHandler? AutoInductionClicked;
    public event EventHandler? SilentArmClicked;

    public bool IsOpen => _isOpen;

    public KeyFobView(Context context) : base(context)
    {
        SetLayerType(LayerType.Software, null);
        Clickable = true;
        Focusable = true;
        InitCarbonTexture();
    }

    public void SetAlarmState(string stateName)
    {
        _stateName = stateName;
        Invalidate();
    }

    public void SetBleState(BleIndicatorState state)
    {
        if (_bleState == state)
        {
            return;
        }
        _bleState = state;
        Invalidate();
    }

    public void SetAutoInductionEnabled(bool enabled)
    {
        if (_autoInductionEnabled == enabled)
        {
            return;
        }
        _autoInductionEnabled = enabled;
        Invalidate();
    }

    public void SetButton3Mode(bool useTailbox)
    {
        if (_btn3UseTailbox == useTailbox)
        {
            return;
        }
        _btn3UseTailbox = useTailbox;
        Invalidate();
    }

    public void SetPlateInfo(string vehicle, string year, string plate, string color, string vin, string owner)
    {
        _plateVehicle = string.IsNullOrWhiteSpace(vehicle) ? AlarmPreferences.DefaultPlateVehicle : vehicle.Trim();
        _plateYear = year?.Trim() ?? string.Empty;
        _plateNumber = string.IsNullOrWhiteSpace(plate) ? AlarmPreferences.DefaultPlateNumber : plate.Trim();
        _plateColor = string.IsNullOrWhiteSpace(color) ? AlarmPreferences.DefaultPlateColor : color.Trim();
        _plateVin = string.IsNullOrWhiteSpace(vin) ? AlarmPreferences.DefaultPlateVin : vin.Trim();
        _plateOwner = string.IsNullOrWhiteSpace(owner) ? AlarmPreferences.DefaultPlateOwner : owner.Trim();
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

    public void ToggleOpen()
    {
        SetOpen(!_isOpen, animate: true, playFeedback: true);
    }

    public void SetOpen(bool open, bool animate, bool playFeedback = true)
    {
        CancelHoldAnimation();
        _pressedZone = HitZone.None;
        _isDraggingCover = false;

        bool changed = _isOpen != open;
        _isOpen = open;

        if (playFeedback && Context is not null)
        {
            FeedbackHelper.Play(Context, open ? FeedbackPattern.KeyFlipOpen : FeedbackPattern.KeyFlipClose);
        }

        float target = open ? 1f : 0f;
        _openAnimator?.Cancel();
        _bladeAnimator?.Cancel();

        if (!animate)
        {
            _openProgress = target;
            _coverProgress = target;
            _bladeAngleProgress = target;
            Invalidate();
            if (changed)
            {
                CoverStateChanged?.Invoke(this, _isOpen);
            }
            return;
        }

        float startOpen = _openProgress;
        float startCover = _coverProgress;
        float startBlade = _bladeAngleProgress;

        var openAnim = ValueAnimator.OfFloat(0f, 1f)!;
        openAnim.SetDuration(360);
        openAnim.SetInterpolator(new DecelerateInterpolator(1.6f));
        openAnim.Update += (_, e) =>
        {
            float f = (float)e.Animation!.AnimatedValue!;
            _openProgress = startOpen + (target - startOpen) * f;
            _coverProgress = startCover + (target - startCover) * f;
            Invalidate();
        };
        _openAnimator = openAnim;
        openAnim.Start();

        var bladeAnim = ValueAnimator.OfFloat(0f, 1f)!;
        bladeAnim.SetDuration(open ? 430 : 340);
        bladeAnim.SetInterpolator(open
            ? new OvershootInterpolator(1.35f)
            : new AccelerateDecelerateInterpolator());
        bladeAnim.Update += (_, e) =>
        {
            float f = (float)e.Animation!.AnimatedValue!;
            _bladeAngleProgress = startBlade + (target - startBlade) * f;
            Invalidate();
        };
        _bladeAnimator = bladeAnim;
        bladeAnim.Start();

        if (changed)
        {
            CoverStateChanged?.Invoke(this, _isOpen);
        }
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null || !Enabled || Width <= 0 || Height <= 0)
        {
            return false;
        }

        ComputeTransform(Width, Height, out float scale, out float ox, out float oy);
        float vx = (e.GetX() - ox) / scale;
        float vy = (e.GetY() - oy) / scale;

        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
            {
                _touchStartVx = vx;
                _touchStartVy = vy;
                _isDraggingCover = false;
                _holdTriggered = false;
                _pressedZone = HitTest(vx, vy);

                if (_pressedZone == HitZone.BleIndicator)
                {
                    _bleBtnScale = 0.88f;
                    Invalidate();
                    return true;
                }

                if (_pressedZone == HitZone.KeyRelease)
                {
                    _releaseBtnScale = 0.88f;
                    Invalidate();
                    return true;
                }

                if (_pressedZone == HitZone.AutoInductionBtn)
                {
                    _autoBtnScale = 0.88f;
                    Invalidate();
                    return true;
                }

                if (_pressedZone == HitZone.SilentArmBtn)
                {
                    _silentBtnScale = 0.88f;
                    Invalidate();
                    return true;
                }

                if (_pressedZone == HitZone.KeyBlade)
                {
                    Invalidate();
                    return true;
                }

                if (_pressedZone == HitZone.Cover || _pressedZone == HitZone.CoverPanelBtn)
                {
                    _dragStartCoverProgress = _coverProgress;
                    Invalidate();
                    return true;
                }

                if (_isOpen && _openProgress > 0.72f)
                {
                    if (_pressedZone == HitZone.Btn4Panic || (_pressedZone == HitZone.Btn3Action && _btn3UseTailbox))
                    {
                        StartHoldAnimation(_pressedZone);
                    }
                    else if (_pressedZone != HitZone.None)
                    {
                        Invalidate();
                    }
                }
                return true;
            }

            case MotionEventActions.Move:
            {
                if ((_pressedZone == HitZone.Cover || _pressedZone == HitZone.CoverPanelBtn) && !_isOpen)
                {
                    float dy = vy - _touchStartVy;
                    if (!_isDraggingCover && dy > 10f)
                    {
                        _pressedZone = HitZone.Cover;
                        _isDraggingCover = true;
                    }

                    if (_isDraggingCover)
                    {
                        float p = Math.Clamp(_dragStartCoverProgress + dy / 170f, 0f, 1f);
                        _coverProgress = p;
                        _openProgress = p * 0.45f;
                        _bladeAngleProgress = p * 0.35f;
                        Invalidate();
                        return true;
                    }

                    if (_pressedZone == HitZone.CoverPanelBtn && HitTest(vx, vy) != HitZone.CoverPanelBtn)
                    {
                        _pressedZone = HitZone.None;
                        Invalidate();
                    }
                    return true;
                }

                HitZone current = HitTest(vx, vy);
                if (_holdingZone != HitZone.None && current != _holdingZone)
                {
                    CancelHoldAnimation();
                    _pressedZone = HitZone.None;
                    Invalidate();
                }
                else if (_pressedZone != HitZone.None && _pressedZone != current && _holdingZone == HitZone.None)
                {
                    if (_pressedZone == HitZone.KeyRelease)
                    {
                        _releaseBtnScale = 1f;
                    }
                    else if (_pressedZone == HitZone.BleIndicator)
                    {
                        _bleBtnScale = 1f;
                    }
                    else if (_pressedZone == HitZone.AutoInductionBtn)
                    {
                        _autoBtnScale = 1f;
                    }
                    else if (_pressedZone == HitZone.SilentArmBtn)
                    {
                        _silentBtnScale = 1f;
                    }
                    _pressedZone = HitZone.None;
                    Invalidate();
                }
                return true;
            }

            case MotionEventActions.Up:
            {
                _releaseBtnScale = 1f;
                _bleBtnScale = 1f;
                _autoBtnScale = 1f;
                _silentBtnScale = 1f;

                if (_pressedZone == HitZone.BleIndicator)
                {
                    _pressedZone = HitZone.None;
                    Invalidate();
                    if (Distance(vx, vy, BleBadgeX, BleBadgeY) <= 32f)
                    {
                        if (Context is not null)
                        {
                            FeedbackHelper.TriggerHaptic(Context, FeedbackPattern.HoldTick);
                        }
                        BleIndicatorClicked?.Invoke(this, EventArgs.Empty);
                    }
                    return true;
                }

                if (_pressedZone == HitZone.AutoInductionBtn)
                {
                    _pressedZone = HitZone.None;
                    Invalidate();
                    if (Distance(vx, vy, AutoBadgeX, AutoBadgeY) <= 30f)
                    {
                        if (Context is not null)
                        {
                            FeedbackHelper.TriggerHaptic(Context, FeedbackPattern.HoldTick);
                        }
                        AutoInductionClicked?.Invoke(this, EventArgs.Empty);
                    }
                    return true;
                }

                if (_pressedZone == HitZone.SilentArmBtn)
                {
                    _pressedZone = HitZone.None;
                    Invalidate();
                    if (Distance(vx, vy, SilentBadgeX, SilentBadgeY) <= 30f)
                    {
                        SilentArmClicked?.Invoke(this, EventArgs.Empty);
                    }
                    return true;
                }

                if (_pressedZone == HitZone.CoverPanelBtn && !_isOpen)
                {
                    bool hitBtn = HitTest(vx, vy) == HitZone.CoverPanelBtn;
                    _pressedZone = HitZone.None;
                    Invalidate();
                    if (hitBtn)
                    {
                        if (Context is not null)
                        {
                            FeedbackHelper.TriggerHaptic(Context, FeedbackPattern.HoldTick);
                        }
                        OpenTacomaPanelRequested?.Invoke(this, EventArgs.Empty);
                    }
                    return true;
                }

                if (_pressedZone == HitZone.Cover && !_isOpen)
                {
                    if (_isDraggingCover)
                    {
                        bool shouldOpen = _coverProgress >= 0.28f;
                        _isDraggingCover = false;
                        _pressedZone = HitZone.None;
                        SetOpen(shouldOpen, animate: true, playFeedback: shouldOpen);
                    }
                    else
                    {
                        _pressedZone = HitZone.None;
                        TriggerKeyHintPulse();
                        if (Context is not null)
                        {
                            FeedbackHelper.TriggerHaptic(Context, FeedbackPattern.HoldTick);
                        }
                    }
                    return true;
                }

                HitZone released = HitTest(vx, vy);
                HitZone zone = _pressedZone;
                _pressedZone = HitZone.None;

                if (zone == HitZone.KeyRelease && (released == HitZone.KeyRelease || Distance(vx, vy, KeyPivotX, KeyPivotY) <= 34f))
                {
                    ToggleOpen();
                    return true;
                }

                if (zone == HitZone.KeyBlade && released == HitZone.KeyBlade)
                {
                    ToggleOpen();
                    return true;
                }

                if (_holdingZone != HitZone.None)
                {
                    CancelHoldAnimation();
                    Invalidate();
                    return true;
                }

                if (_isOpen && _openProgress > 0.72f && zone == released && !_holdTriggered)
                {
                    switch (zone)
                    {
                        case HitZone.Btn1Lock:
                            LockTriggered?.Invoke(this, EventArgs.Empty);
                            break;
                        case HitZone.Btn2Unlock:
                            UnlockTriggered?.Invoke(this, EventArgs.Empty);
                            break;
                        case HitZone.Btn3Action when !_btn3UseTailbox:
                            Button3Triggered?.Invoke(this, EventArgs.Empty);
                            break;
                    }
                }

                Invalidate();
                return true;
            }

            case MotionEventActions.Cancel:
            {
                _releaseBtnScale = 1f;
                _bleBtnScale = 1f;
                _autoBtnScale = 1f;
                _silentBtnScale = 1f;
                if (_isDraggingCover)
                {
                    _isDraggingCover = false;
                    SetOpen(false, animate: true, playFeedback: false);
                }
                _pressedZone = HitZone.None;
                CancelHoldAnimation();
                Invalidate();
                return true;
            }
        }

        return base.OnTouchEvent(e);
    }

    private HitZone HitTest(float vx, float vy)
    {
        // 0. Botones laterales simétricos (4 esquinas)
        if (Distance(vx, vy, BleBadgeX, BleBadgeY) <= 26f)
        {
            return HitZone.BleIndicator;
        }

        if (Distance(vx, vy, KeyPivotX, KeyPivotY) <= 27f)
        {
            return HitZone.KeyRelease;
        }

        if (Distance(vx, vy, AutoBadgeX, AutoBadgeY) <= 25f)
        {
            return HitZone.AutoInductionBtn;
        }

        if (Distance(vx, vy, SilentBadgeX, SilentBadgeY) <= 25f)
        {
            return HitZone.SilentArmBtn;
        }

        // 2. Hoja metálica extendida arriba cuando está abierta
        if (_isOpen && _bladeAngleProgress > 0.65f && vx >= 208f && vx <= 252f && vy >= 44f && vy <= 228f)
        {
            return HitZone.KeyBlade;
        }

        // 3. Hoja metálica en ranura derecha cuando está plegada (sin solapar botón inferior derecho)
        if (!_isOpen && vx >= 216f && vx <= 248f && vy >= 262f && vy <= 416f)
        {
            return HitZone.KeyBlade;
        }

        // 4. Bahía central (tapa o 4 botones)
        if (vx >= 86f && vx <= 214f && vy >= 212f && vy <= 450f)
        {
            if (!_isOpen || _coverProgress < 0.75f)
            {
                if (!_isOpen && _coverProgress < 0.25f && vx >= 106f && vx <= 194f && vy >= 402f && vy <= 434f)
                {
                    return HitZone.CoverPanelBtn;
                }
                return HitZone.Cover;
            }

            if (vy < 276f)
            {
                return HitZone.Btn1Lock;
            }
            if (vy < 334f)
            {
                return HitZone.Btn2Unlock;
            }
            if (vy < 390f)
            {
                return HitZone.Btn3Action;
            }
            return HitZone.Btn4Panic;
        }

        return HitZone.None;
    }

    private void StartHoldAnimation(HitZone zone)
    {
        CancelHoldAnimation();
        _holdingZone = zone;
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
            if (_holdingZone == zone && !_holdTriggered && _holdProgress >= 0.99f)
            {
                _holdTriggered = true;
                _holdingZone = HitZone.None;
                _holdProgress = 0f;
                _pressedZone = HitZone.None;
                if (Context is not null)
                {
                    FeedbackHelper.TriggerHaptic(Context, FeedbackPattern.HoldTick);
                }
                Invalidate();

                if (zone == HitZone.Btn4Panic)
                {
                    PanicTriggered?.Invoke(this, EventArgs.Empty);
                }
                else if (zone == HitZone.Btn3Action)
                {
                    Button3Triggered?.Invoke(this, EventArgs.Empty);
                }
            }
        };
        _holdAnimator = anim;
        anim.Start();
    }

    private void CancelHoldAnimation()
    {
        _holdAnimator?.Cancel();
        _holdAnimator = null;
        _holdingZone = HitZone.None;
        _holdProgress = 0f;
    }

    private void StartWaveLoop()
    {
        _waveAnimator?.Cancel();
        var anim = ValueAnimator.OfFloat(0f, 1f)!;
        anim.SetDuration(820);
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

    private void TriggerKeyHintPulse()
    {
        _hintAnimator?.Cancel();
        var anim = ValueAnimator.OfFloat(0f, 1f, 0f)!;
        anim.SetDuration(520);
        anim.SetInterpolator(new AccelerateDecelerateInterpolator());
        anim.Update += (_, e) =>
        {
            _hintPulse = (float)e.Animation!.AnimatedValue!;
            Invalidate();
        };
        _hintAnimator = anim;
        anim.Start();
    }

    private void ComputeTransform(float w, float h, out float scale, out float ox, out float oy)
    {
        // Encuadre cerrado: cuerpo [154..520] maximizado al eliminar texto superior/inferior.
        // Encuadre abierto: llave+cuerpo [44..522] completo sin recortar.
        float scaleClosed = Math.Min(w / 224f, h / 364f);
        float scaleOpen = Math.Min(w / 224f, h / 468f);
        scale = scaleClosed + (scaleOpen - scaleClosed) * _openProgress;

        float centerYClosed = 338f;
        float centerYOpen = 283f;
        float centerY = centerYClosed + (centerYOpen - centerYClosed) * _openProgress;

        ox = w * 0.5f - VirtualCenterX * scale;
        oy = h * 0.5f - centerY * scale;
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

        ComputeTransform(w, h, out float scale, out float ox, out float oy);

        canvas.Save();
        canvas.Translate(ox, oy);
        canvas.Scale(scale, scale);

        Color stateColor = GetStateAccentColor();

        // 1. Aura de estado + ondas RF
        DrawAmbientAura(canvas, stateColor);
        if (_isTransmitting)
        {
            DrawRfWaves(canvas);
        }

        // 2. Carcasa metálica gunmetal + fibra de carbono + ranura lateral
        DrawChassis(canvas);

        // 3. Espadín metálico pivotante (visible en la ranura derecha al estar plegado y arriba al abrirse)
        DrawKeyBlade(canvas);

        // 4. LED superior
        DrawTopLed(canvas, stateColor);

        // 5. Bahía central de cristal y los 4 botones neón
        Path bayPath = BuildButtonBayPath();
        DrawButtonBay(canvas, bayPath, stateColor);

        // 6. Tapa blindada corrediza grabada a láser
        if (_coverProgress < 0.995f)
        {
            DrawSlidingCover(canvas, bayPath);
        }

        // 7. 4 botones laterales simétricos (BLE, Llave, Autoinducción, Armado Silencioso)
        DrawLeftBleIndicator(canvas);
        DrawKeyReleaseButton(canvas);
        DrawLowerAutoButton(canvas);
        DrawLowerSilentButton(canvas);

        canvas.Restore();
    }

    private Color GetStateAccentColor() => _stateName switch
    {
        AlarmStateNames.Armed => UiHelpers.AccentDanger,
        AlarmStateNames.Disarmed => UiHelpers.AccentEmerald,
        AlarmStateNames.Muted => UiHelpers.AccentAmber,
        AlarmStateNames.Find => Color.Rgb(255, 165, 20),
        AlarmStateNames.Valet => UiHelpers.AccentViolet,
        _ => UiHelpers.AccentCyan,
    };

    private void DrawAmbientAura(Canvas canvas, Color stateColor)
    {
        _paint.Reset();
        _paint.AntiAlias = true;
        _paint.SetStyle(Paint.Style.Fill);
        int alpha = _isTransmitting ? 96 : (_isOpen ? 64 : 44);
        _paint.SetShader(new RadialGradient(
            VirtualCenterX, 340f, 175f,
            new int[]
            {
                Color.Argb(alpha, stateColor.R, stateColor.G, stateColor.B),
                Color.Argb(18, stateColor.R, stateColor.G, stateColor.B),
                Color.Transparent,
            },
            new float[] { 0f, 0.56f, 1f },
            Shader.TileMode.Clamp!));
        canvas.DrawOval(new RectF(22f, 175f, 278f, 520f), _paint);
        _paint.SetShader(null);
    }

    private void DrawRfWaves(Canvas canvas)
    {
        _paint.Reset();
        _paint.AntiAlias = true;
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeCap = Paint.Cap.Round;

        for (int i = 0; i < 3; i++)
        {
            float p = (_wavePhase + i * 0.33f) % 1f;
            float r = 22f + p * 68f;
            int alpha = (int)((1f - p) * 225f);
            _paint.StrokeWidth = 2.6f - p * 1.1f;
            _paint.Color = Color.Argb(alpha, 56, 189, 248);
            canvas.DrawArc(new RectF(VirtualCenterX - r, 172f - r, VirtualCenterX + r, 172f + r), 220f, 100f, false, _paint);
        }
    }

    private void DrawKeyBlade(Canvas canvas)
    {
        canvas.Save();
        canvas.Rotate(-180f * _bladeAngleProgress, KeyPivotX, KeyPivotY);

        // Cuello base articulado
        _paint.Reset();
        _paint.AntiAlias = true;
        _paint.SetStyle(Paint.Style.Fill);
        _paint.SetShader(new LinearGradient(
            218f, KeyPivotY, 240f, KeyPivotY,
            new int[] { Color.Rgb(95, 106, 122), Color.Rgb(215, 226, 240), Color.Rgb(72, 82, 96) },
            null,
            Shader.TileMode.Clamp!));
        canvas.DrawRoundRect(new RectF(220f, KeyPivotY - 8f, 238f, KeyPivotY + 26f), 4f, 4f, _paint);

        // Hoja principal tallada tipo automotriz (apunta hacia abajo en 0°, hacia arriba en 180°)
        var blade = new Path();
        blade.MoveTo(222f, KeyPivotY + 22f);
        blade.LineTo(236f, KeyPivotY + 22f);
        blade.LineTo(236f, KeyPivotY + 62f);
        blade.LineTo(233.5f, KeyPivotY + 69f);
        blade.LineTo(236f, KeyPivotY + 78f);
        blade.LineTo(233f, KeyPivotY + 90f);
        blade.LineTo(236f, KeyPivotY + 100f);
        blade.LineTo(232.5f, KeyPivotY + 114f);
        blade.LineTo(236f, KeyPivotY + 126f);
        blade.LineTo(233f, KeyPivotY + 144f);
        blade.LineTo(235.5f, KeyPivotY + 158f);
        blade.LineTo(231.5f, KeyPivotY + 178f);
        blade.LineTo(229f, KeyPivotY + 186f);
        blade.LineTo(225f, KeyPivotY + 178f);
        blade.LineTo(222f, KeyPivotY + 152f);
        blade.LineTo(224.5f, KeyPivotY + 136f);
        blade.LineTo(222f, KeyPivotY + 120f);
        blade.LineTo(225f, KeyPivotY + 104f);
        blade.LineTo(222f, KeyPivotY + 86f);
        blade.LineTo(224.5f, KeyPivotY + 72f);
        blade.LineTo(222f, KeyPivotY + 56f);
        blade.Close();

        _paint.SetShader(new LinearGradient(
            221f, KeyPivotY + 22f, 237f, KeyPivotY + 186f,
            new int[] { Color.Rgb(176, 188, 206), Color.Rgb(244, 248, 255), Color.Rgb(118, 130, 148), Color.Rgb(218, 228, 240) },
            new float[] { 0f, 0.34f, 0.68f, 1f },
            Shader.TileMode.Clamp!));
        canvas.DrawPath(blade, _paint);
        _paint.SetShader(null);

        // Borde metálico nítido
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = 1.1f;
        _paint.Color = Color.Rgb(70, 82, 98);
        canvas.DrawPath(blade, _paint);

        // Canal central fresado láser
        var groove = new Path();
        groove.MoveTo(227.5f, KeyPivotY + 34f);
        groove.LineTo(230.5f, KeyPivotY + 34f);
        groove.LineTo(230.5f, KeyPivotY + 166f);
        groove.LineTo(229f, KeyPivotY + 173f);
        groove.LineTo(227.5f, KeyPivotY + 166f);
        groove.Close();

        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = Color.Rgb(58, 68, 84);
        canvas.DrawPath(groove, _paint);

        canvas.Restore();
    }

    private void DrawChassis(Canvas canvas)
    {
        // Silueta exterior ergonómica del control
        var bodyPath = new Path();
        bodyPath.MoveTo(106f, 166f);
        bodyPath.QuadTo(150f, 158f, 194f, 166f);
        bodyPath.CubicTo(224f, 173f, 246f, 200f, 246f, 240f);
        bodyPath.LineTo(246f, 256f);
        // Pequeño rebaje de la ranura lateral derecha para la llave
        bodyPath.LineTo(234f, 258f);
        bodyPath.LineTo(234f, 434f);
        bodyPath.LineTo(242f, 440f);
        bodyPath.CubicTo(238f, 474f, 218f, 494f, 194f, 501f);
        bodyPath.LineTo(182f, 512f);
        bodyPath.QuadTo(150f, 518f, 118f, 512f);
        bodyPath.LineTo(106f, 501f);
        bodyPath.CubicTo(82f, 494f, 62f, 474f, 58f, 436f);
        bodyPath.LineTo(54f, 240f);
        bodyPath.CubicTo(54f, 200f, 76f, 173f, 106f, 166f);
        bodyPath.Close();

        // Sombra suave de cuerpo
        _glowPaint.Reset();
        _glowPaint.AntiAlias = true;
        _glowPaint.SetStyle(Paint.Style.Fill);
        _glowPaint.Color = Color.Argb(160, 2, 6, 18);
        _glowPaint.SetMaskFilter(new BlurMaskFilter(12f, BlurMaskFilter.Blur.Normal!));
        canvas.Save();
        canvas.Translate(0f, 6f);
        canvas.DrawPath(bodyPath, _glowPaint);
        canvas.Restore();
        _glowPaint.SetMaskFilter(null);

        // Cuerpo principal titanio / gunmetal oscuro
        _paint.Reset();
        _paint.AntiAlias = true;
        _paint.SetStyle(Paint.Style.Fill);
        _paint.SetShader(new LinearGradient(
            54f, 164f, 246f, 514f,
            new int[] { Color.Rgb(74, 86, 104), Color.Rgb(34, 42, 56), Color.Rgb(86, 100, 120), Color.Rgb(24, 30, 42) },
            new float[] { 0f, 0.36f, 0.68f, 1f },
            Shader.TileMode.Clamp!));
        canvas.DrawPath(bodyPath, _paint);
        _paint.SetShader(null);

        // Borde metálico exterior
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = 2f;
        _paint.Color = Color.Rgb(138, 154, 176);
        canvas.DrawPath(bodyPath, _paint);

        // Panel interno con fibra de carbono
        var innerCarbon = new Path();
        innerCarbon.MoveTo(110f, 174f);
        innerCarbon.QuadTo(150f, 167f, 190f, 174f);
        innerCarbon.CubicTo(212f, 180f, 225f, 200f, 224f, 232f);
        innerCarbon.LineTo(222f, 444f);
        innerCarbon.CubicTo(218f, 468f, 202f, 484f, 176f, 489f);
        innerCarbon.LineTo(124f, 489f);
        innerCarbon.CubicTo(98f, 484f, 82f, 468f, 78f, 444f);
        innerCarbon.LineTo(76f, 232f);
        innerCarbon.CubicTo(75f, 200f, 88f, 180f, 110f, 174f);
        innerCarbon.Close();

        _paint.SetStyle(Paint.Style.Fill);
        if (_carbonShader is not null)
        {
            _paint.SetShader(_carbonShader);
        }
        else
        {
            _paint.Color = Color.Rgb(15, 22, 34);
        }
        canvas.DrawPath(innerCarbon, _paint);
        _paint.SetShader(null);

        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = 1.2f;
        _paint.Color = Color.Rgb(64, 78, 98);
        canvas.DrawPath(innerCarbon, _paint);

        // Hombros metálicos laterales biselados (izquierdo y derecho)
        DrawSideArmors(canvas);

        // Filamentos laterales neón cyan en los hombros superiores
        _glowPaint.Reset();
        _glowPaint.AntiAlias = true;
        _glowPaint.SetStyle(Paint.Style.Stroke);
        _glowPaint.StrokeCap = Paint.Cap.Round;
        _glowPaint.StrokeWidth = 3.2f;
        _glowPaint.Color = Color.Argb(170, 56, 189, 248);
        _glowPaint.SetMaskFilter(new BlurMaskFilter(4.5f, BlurMaskFilter.Blur.Normal!));

        var leftWing = new Path();
        leftWing.MoveTo(96f, 184f);
        leftWing.QuadTo(78f, 198f, 76f, 220f);

        var rightWing = new Path();
        rightWing.MoveTo(204f, 184f);
        rightWing.QuadTo(222f, 198f, 224f, 220f);

        canvas.DrawPath(leftWing, _glowPaint);
        canvas.DrawPath(rightWing, _glowPaint);
        _glowPaint.SetMaskFilter(null);

        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeCap = Paint.Cap.Round;
        _paint.StrokeWidth = 1.5f;
        _paint.Color = Color.Rgb(125, 225, 255);
        canvas.DrawPath(leftWing, _paint);
        canvas.DrawPath(rightWing, _paint);

        // Hueco de argolla inferior + tornillos metálicos
        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = UiHelpers.BgBase;
        canvas.DrawRoundRect(new RectF(122f, 496f, 178f, 507f), 5f, 5f, _paint);
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = 1.3f;
        _paint.Color = Color.Rgb(128, 144, 166);
        canvas.DrawRoundRect(new RectF(122f, 496f, 178f, 507f), 5f, 5f, _paint);

        DrawScrew(canvas, 108f, 480f);
        DrawScrew(canvas, 192f, 480f);
    }

    private void DrawSideArmors(Canvas canvas)
    {
        // Armadura izquierda ergonómica
        var leftArmor = new Path();
        leftArmor.MoveTo(62f, 240f);
        leftArmor.CubicTo(62f, 210f, 75f, 190f, 94f, 180f);
        leftArmor.LineTo(84f, 218f);
        leftArmor.LineTo(84f, 444f);
        leftArmor.LineTo(98f, 482f);
        leftArmor.CubicTo(75f, 472f, 64f, 452f, 62f, 428f);
        leftArmor.Close();

        _paint.SetStyle(Paint.Style.Fill);
        _paint.SetShader(new LinearGradient(
            60f, 180f, 96f, 480f,
            new int[] { Color.Rgb(108, 122, 142), Color.Rgb(42, 52, 68), Color.Rgb(86, 100, 118) },
            null,
            Shader.TileMode.Clamp!));
        canvas.DrawPath(leftArmor, _paint);

        // Ranura derecha para la llave (fondo oscuro biselado abierto para lucir el espadín metálico)
        _paint.SetShader(null);
        _paint.Color = Color.Rgb(10, 15, 25);
        canvas.DrawRoundRect(new RectF(219f, 254f, 240f, 434f), 4f, 4f, _paint);

        // Armadura derecha bordeando la bahía central (deja libre el canal x: 221..240 para el espadín)
        var rightArmor = new Path();
        rightArmor.MoveTo(206f, 180f);
        rightArmor.CubicTo(226f, 190f, 238f, 210f, 238f, 244f);
        rightArmor.LineTo(219f, 258f);
        rightArmor.LineTo(216f, 444f);
        rightArmor.LineTo(202f, 482f);
        rightArmor.CubicTo(216f, 475f, 226f, 462f, 232f, 442f);
        rightArmor.LineTo(221f, 434f);
        rightArmor.LineTo(221f, 258f);
        rightArmor.LineTo(214f, 218f);
        rightArmor.Close();

        _paint.SetShader(new LinearGradient(
            204f, 180f, 238f, 480f,
            new int[] { Color.Rgb(120, 134, 154), Color.Rgb(46, 56, 72), Color.Rgb(94, 108, 128) },
            null,
            Shader.TileMode.Clamp!));
        canvas.DrawPath(rightArmor, _paint);
        _paint.SetShader(null);
    }

    private void DrawScrew(Canvas canvas, float cx, float cy)
    {
        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = Color.Rgb(98, 112, 130);
        canvas.DrawCircle(cx, cy, 4.2f, _paint);
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = 1f;
        _paint.Color = Color.Rgb(30, 38, 50);
        canvas.DrawCircle(cx, cy, 4.2f, _paint);
        canvas.DrawLine(cx - 2.3f, cy, cx + 2.3f, cy, _paint);
    }

    private void DrawTopLed(Canvas canvas, Color stateColor)
    {
        // Marco empotrado del LED
        _paint.Reset();
        _paint.AntiAlias = true;
        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = Color.Rgb(12, 18, 30);
        canvas.DrawRoundRect(new RectF(116f, 182f, 184f, 196f), 6f, 6f, _paint);

        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = 1f;
        _paint.Color = Color.Rgb(72, 86, 108);
        canvas.DrawRoundRect(new RectF(116f, 182f, 184f, 196f), 6f, 6f, _paint);

        Color ledColor = _isTransmitting ? UiHelpers.AccentCyan : stateColor;
        int haloAlpha = _isTransmitting ? 220 : (_isOpen ? 150 : 95);

        _glowPaint.Reset();
        _glowPaint.AntiAlias = true;
        _glowPaint.SetStyle(Paint.Style.Fill);
        _glowPaint.Color = Color.Argb(haloAlpha, ledColor.R, ledColor.G, ledColor.B);
        _glowPaint.SetMaskFilter(new BlurMaskFilter(_isTransmitting ? 8f : 5f, BlurMaskFilter.Blur.Normal!));
        canvas.DrawRoundRect(new RectF(122f, 185f, 178f, 193f), 4f, 4f, _glowPaint);
        _glowPaint.SetMaskFilter(null);

        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = _isTransmitting ? Color.Rgb(190, 245, 255) : ledColor;
        canvas.DrawRoundRect(new RectF(124f, 186.5f, 176f, 191.5f), 3f, 3f, _paint);
    }

    private static Path BuildButtonBayPath()
    {
        var p = new Path();
        p.MoveTo(106f, 214f);
        p.LineTo(194f, 214f);
        p.QuadTo(212f, 214f, 210f, 232f);
        p.LineTo(202f, 430f);
        p.QuadTo(200f, 446f, 182f, 446f);
        p.LineTo(118f, 446f);
        p.QuadTo(100f, 446f, 98f, 430f);
        p.LineTo(90f, 232f);
        p.QuadTo(88f, 214f, 106f, 214f);
        p.Close();
        return p;
    }

    private void DrawButtonBay(Canvas canvas, Path bayPath, Color stateColor)
    {
        // Vidrio ahumado oscuro
        _paint.Reset();
        _paint.AntiAlias = true;
        _paint.SetStyle(Paint.Style.Fill);
        _paint.SetShader(new LinearGradient(
            94f, 214f, 206f, 446f,
            new int[] { Color.Rgb(12, 22, 38), Color.Rgb(6, 12, 24), Color.Rgb(14, 24, 40) },
            null,
            Shader.TileMode.Clamp!));
        canvas.DrawPath(bayPath, _paint);
        _paint.SetShader(null);

        // Contorno exterior neón del panel
        _glowPaint.Reset();
        _glowPaint.AntiAlias = true;
        _glowPaint.SetStyle(Paint.Style.Stroke);
        _glowPaint.StrokeWidth = 2.8f;
        _glowPaint.Color = Color.Argb((int)(110 + 95 * _openProgress), 56, 189, 248);
        _glowPaint.SetMaskFilter(new BlurMaskFilter(4f, BlurMaskFilter.Blur.Normal!));
        canvas.DrawPath(bayPath, _glowPaint);
        _glowPaint.SetMaskFilter(null);

        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = 1.4f;
        _paint.Color = Color.Argb((int)(140 + 115 * _openProgress), 88, 210, 255);
        canvas.DrawPath(bayPath, _paint);

        // Separadores luminosos horizontales entre los 4 botones
        float[] sepYs = { 276f, 333f, 389f };
        float[] sepHalfW = { 49f, 47f, 45f };
        for (int i = 0; i < sepYs.Length; i++)
        {
            float y = sepYs[i];
            float hw = sepHalfW[i];
            Color sepColor = i == 2 ? Color.Rgb(248, 113, 113) : UiHelpers.AccentCyan;
            _paint.SetStyle(Paint.Style.Fill);
            _paint.Color = Color.Argb((int)(85 + 125 * _openProgress), sepColor.R, sepColor.G, sepColor.B);
            canvas.DrawRoundRect(new RectF(VirtualCenterX - hw * 0.55f, y - 2f, VirtualCenterX + hw * 0.55f, y + 2f), 2f, 2f, _paint);

            _paint.StrokeWidth = 1f;
            _paint.SetStyle(Paint.Style.Stroke);
            _paint.Color = Color.Argb((int)(55 + 90 * _openProgress), 56, 189, 248);
            canvas.DrawLine(VirtualCenterX - hw, y, VirtualCenterX + hw, y, _paint);
        }

        // Iluminación progresiva al abrir la tapa
        float power = 0.22f + 0.78f * _openProgress;

        // Botón 1 — Bloquear (0x80)
        DrawFobButton(
            canvas,
            HitZone.Btn1Lock,
            cy: 245f,
            accent: _stateName == AlarmStateNames.Armed ? UiHelpers.AccentDanger : UiHelpers.AccentCyan,
            power: power,
            isActiveState: _stateName == AlarmStateNames.Armed,
            drawAction: (c, x, y, col, p) => DrawNeonLockIcon(c, x, y, 14.5f, col, locked: true, p));

        // Botón 2 — Desbloquear (0x40)
        DrawFobButton(
            canvas,
            HitZone.Btn2Unlock,
            cy: 304f,
            accent: _stateName == AlarmStateNames.Disarmed ? UiHelpers.AccentEmerald : UiHelpers.AccentCyan,
            power: power,
            isActiveState: _stateName == AlarmStateNames.Disarmed,
            drawAction: (c, x, y, col, p) => DrawNeonLockIcon(c, x, y, 14.5f, col, locked: false, p));

        // Botón 3 — Silencio (0x20) o Cajuela / Canal 2 (0x30)
        Color btn3Color = _btn3UseTailbox
            ? UiHelpers.AccentCyan
            : (_stateName == AlarmStateNames.Muted ? UiHelpers.AccentAmber : UiHelpers.AccentCyan);
        DrawFobButton(
            canvas,
            HitZone.Btn3Action,
            cy: 361f,
            accent: btn3Color,
            power: power,
            isActiveState: !_btn3UseTailbox && _stateName == AlarmStateNames.Muted,
            drawAction: (c, x, y, col, p) =>
            {
                if (_btn3UseTailbox)
                {
                    DrawNeonTrunkCarIcon(c, x, y, col, p);
                }
                else
                {
                    DrawNeonMuteIcon(c, x, y, col, p);
                }
            });

        // Botón 4 — Pánico / Buscar (0x10, Hold 0.6 s)
        DrawFobButton(
            canvas,
            HitZone.Btn4Panic,
            cy: 417f,
            accent: Color.Rgb(255, 78, 36),
            power: power,
            isActiveState: _stateName == AlarmStateNames.Find,
            drawAction: (c, x, y, col, p) => DrawNeonHornIcon(c, x, y, col, p));

        // Reflejo diagonal sutil sobre todo el cristal
        canvas.Save();
        canvas.ClipPath(bayPath);
        _paint.Reset();
        _paint.AntiAlias = true;
        _paint.SetStyle(Paint.Style.Fill);
        _paint.SetShader(new LinearGradient(
            90f, 214f, 175f, 340f,
            new int[] { Color.Argb(28, 255, 255, 255), Color.Transparent },
            null,
            Shader.TileMode.Clamp!));
        var gloss = new Path();
        gloss.MoveTo(88f, 214f);
        gloss.LineTo(192f, 214f);
        gloss.LineTo(92f, 355f);
        gloss.Close();
        canvas.DrawPath(gloss, _paint);
        _paint.SetShader(null);
        canvas.Restore();
    }

    private void DrawFobButton(
        Canvas canvas,
        HitZone zone,
        float cy,
        Color accent,
        float power,
        bool isActiveState,
        Action<Canvas, float, float, Color, Paint> drawAction)
    {
        bool pressed = _pressedZone == zone;
        bool holding = _holdingZone == zone;
        float btnScale = pressed ? 0.93f : 1f;

        canvas.Save();
        canvas.Scale(btnScale, btnScale, VirtualCenterX, cy);

        // Resplandor de fondo cuando se presiona o es estado activo
        if (pressed || isActiveState || holding)
        {
            _paint.Reset();
            _paint.AntiAlias = true;
            _paint.SetStyle(Paint.Style.Fill);
            int bgAlpha = pressed ? 58 : (holding ? 46 : 26);
            _paint.Color = Color.Argb(bgAlpha, accent.R, accent.G, accent.B);
            canvas.DrawRoundRect(new RectF(103f, cy - 23f, 197f, cy + 23f), 10f, 10f, _paint);
        }

        // Progreso de retención (0.6 s) para Pánico o Canal 2
        if (holding && _holdProgress > 0.01f)
        {
            _paint.Reset();
            _paint.AntiAlias = true;
            _paint.SetStyle(Paint.Style.Stroke);
            _paint.StrokeWidth = 2.4f;
            _paint.Color = accent;
            canvas.DrawRoundRect(new RectF(104f, cy - 22f, 196f, cy + 22f), 9f, 9f, _paint);

            _paint.SetStyle(Paint.Style.Fill);
            _paint.Color = accent;
            float barW = 76f * _holdProgress;
            canvas.DrawRoundRect(new RectF(112f, cy + 17f, 112f + barW, cy + 20.5f), 2f, 2f, _paint);
        }

        // Halo neón del ícono
        int glowAlpha = (int)((pressed ? 235 : 165) * power);
        Color iconColor = Color.Argb((int)(255 * power), accent.R, accent.G, accent.B);

        _glowPaint.Reset();
        _glowPaint.AntiAlias = true;
        _glowPaint.SetStyle(Paint.Style.Stroke);
        _glowPaint.StrokeCap = Paint.Cap.Round;
        _glowPaint.StrokeJoin = Paint.Join.Round;
        _glowPaint.StrokeWidth = 4.2f;
        _glowPaint.Color = Color.Argb(glowAlpha, accent.R, accent.G, accent.B);
        _glowPaint.SetMaskFilter(new BlurMaskFilter(5.5f, BlurMaskFilter.Blur.Normal!));
        drawAction(canvas, VirtualCenterX, cy, Color.Argb(glowAlpha, accent.R, accent.G, accent.B), _glowPaint);
        _glowPaint.SetMaskFilter(null);

        _paint.Reset();
        _paint.AntiAlias = true;
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeCap = Paint.Cap.Round;
        _paint.StrokeJoin = Paint.Join.Round;
        _paint.StrokeWidth = 2.1f;
        _paint.Color = iconColor;
        drawAction(canvas, VirtualCenterX, cy, iconColor, _paint);

        canvas.Restore();
    }

    private static void DrawNeonLockIcon(Canvas canvas, float cx, float cy, float r, Color color, bool locked, Paint paint)
    {
        paint.Color = color;
        Paint.Style? prevStyle = paint.GetStyle();
        paint.SetStyle(Paint.Style.Stroke);

        var body = new RectF(cx - r * 0.72f, cy - r * 0.1f, cx + r * 0.72f, cy + r * 0.85f);
        canvas.DrawRoundRect(body, 2.5f, 2.5f, paint);

        if (locked)
        {
            canvas.DrawArc(new RectF(cx - r * 0.45f, cy - r * 0.88f, cx + r * 0.45f, cy + r * 0.08f), 180f, 180f, false, paint);
            canvas.DrawLine(cx - r * 0.45f, cy - r * 0.40f, cx - r * 0.45f, cy - r * 0.1f, paint);
            canvas.DrawLine(cx + r * 0.45f, cy - r * 0.40f, cx + r * 0.45f, cy - r * 0.1f, paint);
        }
        else
        {
            canvas.DrawArc(new RectF(cx - r * 0.18f, cy - r * 0.94f, cx + r * 0.74f, cy - r * 0.02f), 192f, 168f, false, paint);
            canvas.DrawLine(cx - r * 0.18f, cy - r * 0.48f, cx - r * 0.18f, cy - r * 0.1f, paint);
        }

        paint.SetStyle(Paint.Style.Fill);
        canvas.DrawCircle(cx, cy + r * 0.28f, 1.9f, paint);
        paint.SetStyle(Paint.Style.Stroke);
        canvas.DrawLine(cx, cy + r * 0.34f, cx, cy + r * 0.56f, paint);
        if (prevStyle is not null)
        {
            paint.SetStyle(prevStyle);
        }
    }

    private static void DrawNeonMuteIcon(Canvas canvas, float cx, float cy, Color color, Paint paint)
    {
        paint.Color = color;

        var spk = new Path();
        spk.MoveTo(cx - 12f, cy - 4.5f);
        spk.LineTo(cx - 5.5f, cy - 4.5f);
        spk.LineTo(cx + 2f, cy - 11f);
        spk.LineTo(cx + 2f, cy + 11f);
        spk.LineTo(cx - 5.5f, cy + 4.5f);
        spk.LineTo(cx - 12f, cy + 4.5f);
        spk.Close();
        canvas.DrawPath(spk, paint);

        canvas.DrawLine(cx + 7f, cy - 5f, cx + 15f, cy + 5f, paint);
        canvas.DrawLine(cx + 15f, cy - 5f, cx + 7f, cy + 5f, paint);
    }

    private static void DrawNeonTrunkCarIcon(Canvas canvas, float cx, float cy, Color color, Paint paint)
    {
        paint.Color = color;

        // Silueta lateral con cajuela levantada (similar a la imagen de referencia)
        var car = new Path();
        car.MoveTo(cx - 21f, cy + 6f);
        car.LineTo(cx - 21f, cy + 0f);
        car.LineTo(cx - 12f, cy - 2f);
        car.LineTo(cx - 4f, cy - 9f);
        car.LineTo(cx + 9f, cy - 9f);
        car.LineTo(cx + 18f, cy - 11f); // tapa de cajuela levantada hacia la derecha
        car.MoveTo(cx + 9f, cy - 2f);
        car.LineTo(cx + 21f, cy - 1f);
        car.LineTo(cx + 22f, cy + 6f);
        car.LineTo(cx + 16f, cy + 6f);
        car.MoveTo(cx + 9f, cy + 6f);
        car.LineTo(cx - 9f, cy + 6f);
        car.MoveTo(cx - 16f, cy + 6f);
        car.LineTo(cx - 21f, cy + 6f);
        canvas.DrawPath(car, paint);

        canvas.DrawCircle(cx - 12.5f, cy + 6.5f, 3.6f, paint);
        canvas.DrawCircle(cx + 12.5f, cy + 6.5f, 3.6f, paint);
    }

    private static void DrawNeonHornIcon(Canvas canvas, float cx, float cy, Color color, Paint paint)
    {
        paint.Color = color;

        // Megáfono / claxon central
        var horn = new Path();
        horn.MoveTo(cx - 7f, cy - 4f);
        horn.LineTo(cx - 2f, cy - 4f);
        horn.LineTo(cx + 6.5f, cy - 10f);
        horn.LineTo(cx + 6.5f, cy + 10f);
        horn.LineTo(cx - 2f, cy + 4f);
        horn.LineTo(cx - 7f, cy + 4f);
        horn.Close();
        canvas.DrawPath(horn, paint);

        // Ondas sonoras laterales ((( )))
        canvas.DrawArc(new RectF(cx + 8f, cy - 7f, cx + 14f, cy + 7f), -55f, 110f, false, paint);
        canvas.DrawArc(new RectF(cx + 10f, cy - 11f, cx + 19f, cy + 11f), -55f, 110f, false, paint);
        canvas.DrawArc(new RectF(cx - 14f, cy - 7f, cx - 8f, cy + 7f), 125f, 110f, false, paint);
        canvas.DrawArc(new RectF(cx - 19f, cy - 11f, cx - 10f, cy + 11f), 125f, 110f, false, paint);
    }

    private void DrawSlidingCover(Canvas canvas, Path bayPath)
    {
        const float bayHeight = 236f;

        canvas.Save();
        canvas.ClipPath(bayPath);
        canvas.Translate(0f, bayHeight * _coverProgress);

        // 1. Base de fibra de carbono de la tapa blindada
        _paint.Reset();
        _paint.AntiAlias = true;
        _paint.SetStyle(Paint.Style.Fill);
        if (_carbonShader is not null)
        {
            _paint.SetShader(_carbonShader);
        }
        else
        {
            _paint.Color = Color.Rgb(16, 24, 38);
        }
        canvas.DrawPath(bayPath, _paint);
        _paint.SetShader(null);

        // 2. Placa central de titanio cepillado oscuro
        var plateRect = new RectF(97f, 222f, 203f, 438f);
        _paint.SetShader(new LinearGradient(
            plateRect.Left, plateRect.Top, plateRect.Right, plateRect.Bottom,
            new int[] { Color.Rgb(42, 54, 72), Color.Rgb(17, 25, 39), Color.Rgb(34, 46, 64), Color.Rgb(14, 21, 34) },
            new float[] { 0f, 0.36f, 0.72f, 1f },
            Shader.TileMode.Clamp!));
        canvas.DrawRoundRect(plateRect, 11f, 11f, _paint);
        _paint.SetShader(null);

        // Borde metálico biselado + filamento cyan sutil
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = 1.3f;
        _paint.Color = Color.Argb(155, 56, 189, 248);
        canvas.DrawRoundRect(plateRect, 11f, 11f, _paint);

        _paint.StrokeWidth = 0.8f;
        _paint.Color = Color.Argb(95, 226, 232, 240);
        canvas.DrawRoundRect(new RectF(100f, 225f, 200f, 435f), 9f, 9f, _paint);

        // Micro-remaches en las 4 esquinas
        DrawRivet(canvas, 106f, 231f);
        DrawRivet(canvas, 194f, 231f);
        DrawRivet(canvas, 106f, 429f);
        DrawRivet(canvas, 194f, 429f);

        // 3. Emblema geométrico superior
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = 1.4f;
        _paint.Color = UiHelpers.AccentCyan;
        canvas.DrawOval(new RectF(138f, 228f, 162f, 240f), _paint);
        canvas.DrawOval(new RectF(145f, 228.5f, 155f, 239.5f), _paint);
        canvas.DrawLine(140f, 233f, 160f, 233f, _paint);

        // 4. Datos grabados a láser (con auto-ajuste de ancho para nunca desbordarse)
        const float maxTextWidth = 88f;

        // Vehículo
        DrawFittedText(canvas, _plateVehicle.ToUpperInvariant(), VirtualCenterX, 255f, maxTextWidth, 10f, UiHelpers.TextPrimary, UiHelpers.FontBold);

        // Año / Color con indicador esmeralda
        string colorLine = string.IsNullOrEmpty(_plateYear)
            ? $"COLOR {_plateColor.ToUpperInvariant()}"
            : $"{_plateYear.ToUpperInvariant()} · COLOR {_plateColor.ToUpperInvariant()}";
        DrawFittedText(canvas, colorLine, VirtualCenterX + 3f, 267f, maxTextWidth - 8f, 7f, UiHelpers.TextSecondary, UiHelpers.FontMedium);
        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = UiHelpers.AccentEmerald;
        float dotX = VirtualCenterX - Math.Min(maxTextWidth * 0.5f, _textPaint.MeasureText(colorLine) * 0.5f) - 3.5f;
        canvas.DrawCircle(dotX, 264.5f, 2.2f, _paint);

        // Separador luminoso cyan
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = 0.9f;
        _paint.Color = Color.Argb(150, 56, 189, 248);
        canvas.DrawLine(112f, 275f, 188f, 275f, _paint);

        // Recuadro empotrado de Placa
        var plateBox = new RectF(107f, 281f, 193f, 313f);
        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = Color.Argb(215, 8, 13, 24);
        canvas.DrawRoundRect(plateBox, 6f, 6f, _paint);
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = 0.9f;
        _paint.Color = Color.Argb(115, 56, 189, 248);
        canvas.DrawRoundRect(plateBox, 6f, 6f, _paint);

        DrawFittedText(canvas, "PLACA", VirtualCenterX, 291f, maxTextWidth, 6f, UiHelpers.AccentCyan, UiHelpers.FontBold);
        DrawFittedText(canvas, _plateNumber.ToUpperInvariant(), VirtualCenterX, 307f, 78f, 11.8f, UiHelpers.TextPrimary, UiHelpers.FontMono);

        // Propietario
        DrawFittedText(canvas, "PROPIETARIO", VirtualCenterX, 326f, maxTextWidth, 6f, UiHelpers.TextMuted, UiHelpers.FontBold);
        DrawFittedText(canvas, _plateOwner.ToUpperInvariant(), VirtualCenterX, 340f, maxTextWidth, 9.4f, UiHelpers.TextPrimary, UiHelpers.FontBold);

        // VIN técnico en barra inferior
        var vinBox = new RectF(104f, 348f, 196f, 368f);
        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = Color.Argb(170, 9, 15, 28);
        canvas.DrawRoundRect(vinBox, 5f, 5f, _paint);
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = 0.7f;
        _paint.Color = Color.Argb(75, 148, 163, 184);
        canvas.DrawRoundRect(vinBox, 5f, 5f, _paint);

        DrawFittedText(canvas, $"VIN {_plateVin.ToUpperInvariant()}", VirtualCenterX, 360.5f, 84f, 6.6f, UiHelpers.AccentCyan, UiHelpers.FontMono);

        // 5. Estrías metálicas antideslizantes + indicación de apertura
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeCap = Paint.Cap.Round;
        _paint.StrokeWidth = 1.4f;
        _paint.Color = Color.Rgb(115, 130, 152);
        canvas.DrawLine(132f, 377f, 168f, 377f, _paint);
        canvas.DrawLine(136f, 381.5f, 164f, 381.5f, _paint);
        canvas.DrawLine(140f, 386f, 160f, 386f, _paint);

        DrawFittedText(canvas, "▼ DESLIZAR O PULSAR LLAVE", VirtualCenterX, 397f, 86f, 5.5f, Color.Argb(195, 125, 211, 252), UiHelpers.FontBold);

        // 6. Botón integrado para abrir Panel Tacoma
        bool panelBtnPressed = _pressedZone == HitZone.CoverPanelBtn;
        var panelRect = new RectF(109f, 405f, 191f, 429f);
        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = panelBtnPressed ? Color.Argb(75, 56, 189, 248) : Color.Argb(215, 10, 18, 34);
        canvas.DrawRoundRect(panelRect, 8f, 8f, _paint);
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = panelBtnPressed ? 1.4f : 0.9f;
        _paint.Color = panelBtnPressed ? UiHelpers.AccentCyan : Color.Argb(150, 56, 189, 248);
        canvas.DrawRoundRect(panelRect, 8f, 8f, _paint);

        DrawFittedText(canvas, "PANEL TACOMA ›", VirtualCenterX, 420f, 74f, 6.8f, UiHelpers.TextPrimary, UiHelpers.FontBold);

        canvas.Restore();
    }

    private void DrawRivet(Canvas canvas, float cx, float cy)
    {
        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = Color.Rgb(120, 136, 158);
        canvas.DrawCircle(cx, cy, 2f, _paint);
    }

    private void DrawFittedText(
        Canvas canvas,
        string text,
        float cx,
        float baselineY,
        float maxWidth,
        float targetSize,
        Color color,
        Typeface typeface)
    {
        _textPaint.Reset();
        _textPaint.AntiAlias = true;
        _textPaint.SetTypeface(typeface);
        _textPaint.TextAlign = Paint.Align.Center;
        _textPaint.Color = color;

        float size = targetSize;
        _textPaint.TextSize = size;
        float measured = _textPaint.MeasureText(text);
        if (measured > maxWidth && measured > 0f)
        {
            size = Math.Max(4.8f, size * (maxWidth / measured));
            _textPaint.TextSize = size;
        }

        canvas.DrawText(text, cx, baselineY, _textPaint);
    }

    private void DrawLeftBleIndicator(Canvas canvas)
    {
        Color stateColor = _bleState switch
        {
            BleIndicatorState.Ready => UiHelpers.AccentEmerald,
            BleIndicatorState.PermissionMissing => UiHelpers.AccentAmber,
            _ => UiHelpers.AccentDanger,
        };

        canvas.Save();
        canvas.Scale(_bleBtnScale, _bleBtnScale, BleBadgeX, BleBadgeY);

        // Halo neón indicador de estado BLE
        _glowPaint.Reset();
        _glowPaint.AntiAlias = true;
        _glowPaint.SetStyle(Paint.Style.Stroke);
        _glowPaint.StrokeWidth = 3f;
        _glowPaint.Color = Color.Argb(165, stateColor.R, stateColor.G, stateColor.B);
        _glowPaint.SetMaskFilter(new BlurMaskFilter(4.5f, BlurMaskFilter.Blur.Normal!));
        canvas.DrawCircle(BleBadgeX, BleBadgeY, BleBadgeRadius + 1f, _glowPaint);
        _glowPaint.SetMaskFilter(null);

        // Anillo metálico maquinado
        _paint.Reset();
        _paint.AntiAlias = true;
        _paint.SetStyle(Paint.Style.Fill);
        _paint.SetShader(new LinearGradient(
            BleBadgeX - BleBadgeRadius, BleBadgeY - BleBadgeRadius,
            BleBadgeX + BleBadgeRadius, BleBadgeY + BleBadgeRadius,
            new int[] { Color.Rgb(176, 190, 210), Color.Rgb(58, 70, 88), Color.Rgb(136, 152, 174) },
            null,
            Shader.TileMode.Clamp!));
        canvas.DrawCircle(BleBadgeX, BleBadgeY, BleBadgeRadius, _paint);
        _paint.SetShader(null);

        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = 1.2f;
        _paint.Color = stateColor;
        canvas.DrawCircle(BleBadgeX, BleBadgeY, BleBadgeRadius, _paint);

        // Centro oscuro para símbolo Bluetooth
        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = Color.Rgb(12, 19, 32);
        canvas.DrawCircle(BleBadgeX, BleBadgeY, BleBadgeRadius * 0.74f, _paint);

        // Símbolo vectorial Bluetooth
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeCap = Paint.Cap.Round;
        _paint.StrokeJoin = Paint.Join.Round;
        _paint.StrokeWidth = 1.6f;
        _paint.Color = stateColor;

        var bt = new Path();
        bt.MoveTo(BleBadgeX - 3.2f, BleBadgeY - 3.2f);
        bt.LineTo(BleBadgeX + 3.4f, BleBadgeY + 2.8f);
        bt.LineTo(BleBadgeX - 0.3f, BleBadgeY + 6.2f);
        bt.LineTo(BleBadgeX - 0.3f, BleBadgeY - 6.2f);
        bt.LineTo(BleBadgeX + 3.4f, BleBadgeY - 2.8f);
        bt.LineTo(BleBadgeX - 3.2f, BleBadgeY + 3.2f);
        canvas.DrawPath(bt, _paint);

        if (_bleState == BleIndicatorState.BluetoothOff)
        {
            _paint.StrokeWidth = 1.8f;
            canvas.DrawLine(BleBadgeX - 5.5f, BleBadgeY - 5.5f, BleBadgeX + 5.5f, BleBadgeY + 5.5f, _paint);
        }
        else if (_bleState == BleIndicatorState.PermissionMissing)
        {
            _paint.SetStyle(Paint.Style.Fill);
            canvas.DrawCircle(BleBadgeX + 5.5f, BleBadgeY - 5f, 1.8f, _paint);
        }

        canvas.Restore();
    }

    private void DrawLowerAutoButton(Canvas canvas)
    {
        Color accent = _autoInductionEnabled ? UiHelpers.AccentViolet : Color.Rgb(126, 142, 164);

        canvas.Save();
        canvas.Scale(_autoBtnScale, _autoBtnScale, AutoBadgeX, AutoBadgeY);

        if (_autoInductionEnabled || _pressedZone == HitZone.AutoInductionBtn)
        {
            _glowPaint.Reset();
            _glowPaint.AntiAlias = true;
            _glowPaint.SetStyle(Paint.Style.Stroke);
            _glowPaint.StrokeWidth = 3f;
            _glowPaint.Color = Color.Argb(_autoInductionEnabled ? 175 : 120, UiHelpers.AccentViolet.R, UiHelpers.AccentViolet.G, UiHelpers.AccentViolet.B);
            _glowPaint.SetMaskFilter(new BlurMaskFilter(4.5f, BlurMaskFilter.Blur.Normal!));
            canvas.DrawCircle(AutoBadgeX, AutoBadgeY, LowerBadgeRadius + 1f, _glowPaint);
            _glowPaint.SetMaskFilter(null);
        }

        DrawMachinedSideBezel(canvas, AutoBadgeX, AutoBadgeY, LowerBadgeRadius, _autoInductionEnabled ? UiHelpers.AccentViolet : Color.Rgb(125, 140, 162));

        // Ícono de ondas / proximidad ((•))
        _paint.Reset();
        _paint.AntiAlias = true;
        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = accent;
        canvas.DrawCircle(AutoBadgeX, AutoBadgeY, 1.8f, _paint);

        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeCap = Paint.Cap.Round;
        _paint.StrokeWidth = 1.5f;
        canvas.DrawArc(new RectF(AutoBadgeX - 4.5f, AutoBadgeY - 4.5f, AutoBadgeX + 4.5f, AutoBadgeY + 4.5f), -50f, 100f, false, _paint);
        canvas.DrawArc(new RectF(AutoBadgeX - 4.5f, AutoBadgeY - 4.5f, AutoBadgeX + 4.5f, AutoBadgeY + 4.5f), 130f, 100f, false, _paint);
        canvas.DrawArc(new RectF(AutoBadgeX - 7.4f, AutoBadgeY - 7.4f, AutoBadgeX + 7.4f, AutoBadgeY + 7.4f), -52f, 104f, false, _paint);
        canvas.DrawArc(new RectF(AutoBadgeX - 7.4f, AutoBadgeY - 7.4f, AutoBadgeX + 7.4f, AutoBadgeY + 7.4f), 128f, 104f, false, _paint);

        canvas.Restore();
    }

    private void DrawLowerSilentButton(Canvas canvas)
    {
        bool activeGlow = _stateName == AlarmStateNames.Muted || _pressedZone == HitZone.SilentArmBtn;
        Color accent = UiHelpers.AccentAmber;

        canvas.Save();
        canvas.Scale(_silentBtnScale, _silentBtnScale, SilentBadgeX, SilentBadgeY);

        _glowPaint.Reset();
        _glowPaint.AntiAlias = true;
        _glowPaint.SetStyle(Paint.Style.Stroke);
        _glowPaint.StrokeWidth = activeGlow ? 3.2f : 2.2f;
        _glowPaint.Color = Color.Argb(activeGlow ? 195 : 105, accent.R, accent.G, accent.B);
        _glowPaint.SetMaskFilter(new BlurMaskFilter(4.5f, BlurMaskFilter.Blur.Normal!));
        canvas.DrawCircle(SilentBadgeX, SilentBadgeY, LowerBadgeRadius + 1f, _glowPaint);
        _glowPaint.SetMaskFilter(null);

        DrawMachinedSideBezel(canvas, SilentBadgeX, SilentBadgeY, LowerBadgeRadius, accent);

        // Ícono de luna creciente + micro estrella (Armado silencioso)
        _paint.Reset();
        _paint.AntiAlias = true;
        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeCap = Paint.Cap.Round;
        _paint.StrokeJoin = Paint.Join.Round;
        _paint.StrokeWidth = 1.6f;
        _paint.Color = accent;

        var moon = new Path();
        moon.AddArc(new RectF(SilentBadgeX - 5.8f, SilentBadgeY - 5.6f, SilentBadgeX + 5.2f, SilentBadgeY + 5.6f), 55f, 235f);
        moon.ArcTo(new RectF(SilentBadgeX - 1.5f, SilentBadgeY - 4.8f, SilentBadgeX + 6.8f, SilentBadgeY + 4.4f), 255f, -155f, false);
        moon.Close();
        canvas.DrawPath(moon, _paint);

        // Micro estrella de noche
        _paint.StrokeWidth = 1.2f;
        canvas.DrawLine(SilentBadgeX + 3.8f, SilentBadgeY - 4.4f, SilentBadgeX + 3.8f, SilentBadgeY - 1.2f, _paint);
        canvas.DrawLine(SilentBadgeX + 2.2f, SilentBadgeY - 2.8f, SilentBadgeX + 5.4f, SilentBadgeY - 2.8f, _paint);

        canvas.Restore();
    }

    private void DrawMachinedSideBezel(Canvas canvas, float cx, float cy, float radius, Color ringColor)
    {
        _paint.Reset();
        _paint.AntiAlias = true;
        _paint.SetStyle(Paint.Style.Fill);
        _paint.SetShader(new LinearGradient(
            cx - radius, cy - radius,
            cx + radius, cy + radius,
            new int[] { Color.Rgb(176, 190, 210), Color.Rgb(58, 70, 88), Color.Rgb(136, 152, 174) },
            null,
            Shader.TileMode.Clamp!));
        canvas.DrawCircle(cx, cy, radius, _paint);
        _paint.SetShader(null);

        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = 1.2f;
        _paint.Color = ringColor;
        canvas.DrawCircle(cx, cy, radius, _paint);

        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = Color.Rgb(12, 19, 32);
        canvas.DrawCircle(cx, cy, radius * 0.74f, _paint);
    }

    private void DrawKeyReleaseButton(Canvas canvas)
    {
        canvas.Save();
        canvas.Scale(_releaseBtnScale, _releaseBtnScale, KeyPivotX, KeyPivotY);

        // Halo indicador cuando la tapa está cerrada o recibe toque de aviso
        float pulseAlpha = _isOpen ? 70f : (115f + 130f * _hintPulse);
        _glowPaint.Reset();
        _glowPaint.AntiAlias = true;
        _glowPaint.SetStyle(Paint.Style.Stroke);
        _glowPaint.StrokeWidth = 3f + _hintPulse * 2f;
        _glowPaint.Color = Color.Argb((int)pulseAlpha, 56, 189, 248);
        _glowPaint.SetMaskFilter(new BlurMaskFilter(4.5f, BlurMaskFilter.Blur.Normal!));
        canvas.DrawCircle(KeyPivotX, KeyPivotY, KeyReleaseRadius + 1.5f, _glowPaint);
        _glowPaint.SetMaskFilter(null);

        // Anillo exterior metálico
        _paint.Reset();
        _paint.AntiAlias = true;
        _paint.SetStyle(Paint.Style.Fill);
        _paint.SetShader(new LinearGradient(
            KeyPivotX - KeyReleaseRadius, KeyPivotY - KeyReleaseRadius,
            KeyPivotX + KeyReleaseRadius, KeyPivotY + KeyReleaseRadius,
            new int[] { Color.Rgb(190, 204, 222), Color.Rgb(72, 84, 102), Color.Rgb(150, 165, 185) },
            null,
            Shader.TileMode.Clamp!));
        canvas.DrawCircle(KeyPivotX, KeyPivotY, KeyReleaseRadius, _paint);
        _paint.SetShader(null);

        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = 1.3f;
        _paint.Color = _isOpen ? UiHelpers.AccentCyan : Color.Rgb(210, 224, 240);
        canvas.DrawCircle(KeyPivotX, KeyPivotY, KeyReleaseRadius, _paint);

        // Núcleo interior concéntrico maquinado
        _paint.SetStyle(Paint.Style.Fill);
        _paint.Color = Color.Rgb(48, 58, 74);
        canvas.DrawCircle(KeyPivotX, KeyPivotY, KeyReleaseRadius * 0.62f, _paint);

        _paint.SetStyle(Paint.Style.Stroke);
        _paint.StrokeWidth = 1.3f;
        _paint.Color = Color.Rgb(176, 192, 212);
        canvas.DrawCircle(KeyPivotX, KeyPivotY, KeyReleaseRadius * 0.62f, _paint);

        // Ranura de botón de resorte
        canvas.DrawLine(KeyPivotX - 4.5f, KeyPivotY - 3.5f, KeyPivotX + 4.5f, KeyPivotY + 3.5f, _paint);

        canvas.Restore();
    }

    private void InitCarbonTexture()
    {
        const int size = 8;
        var bmp = Bitmap.CreateBitmap(size, size, Bitmap.Config.Argb8888!);
        using (var c = new Canvas(bmp))
        using (var p = new Paint())
        {
            p.SetStyle(Paint.Style.Fill);
            p.Color = Color.Rgb(10, 15, 27);
            c.DrawRect(0, 0, size, size, p);

            // Trama diagonal 2x2 twill fina
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int phase = (x + y) % 4;
                    if (phase == 0)
                    {
                        p.Color = Color.Rgb(34, 48, 70);
                        c.DrawPoint(x, y, p);
                    }
                    else if (phase == 1)
                    {
                        p.Color = Color.Rgb(20, 30, 46);
                        c.DrawPoint(x, y, p);
                    }
                }
            }
        }

        _carbonBitmap = bmp;
        _carbonShader = new BitmapShader(bmp, Shader.TileMode.Repeat!, Shader.TileMode.Repeat!);
    }

    private static float Distance(float x1, float y1, float x2, float y2)
    {
        float dx = x1 - x2;
        float dy = y1 - y2;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _openAnimator?.Cancel();
            _bladeAnimator?.Cancel();
            _waveAnimator?.Cancel();
            _holdAnimator?.Cancel();
            _hintAnimator?.Cancel();
            _carbonShader?.Dispose();
            _carbonShader = null;
            _carbonBitmap?.Dispose();
            _carbonBitmap = null;
        }
        base.Dispose(disposing);
    }
}
