using Android;
using Android.App;
using Android.Bluetooth;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Text;
using Android.Util;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using TacomaAlarm.AndroidApp.Core;
using TacomaAlarm.AndroidApp.Integrations;
using TacomaAlarm.Core;

namespace TacomaAlarm.AndroidApp.UI;

[Activity(
    Name = "com.tacoma97.caralarm.MainActivity",
    Label = "@string/app_name",
    MainLauncher = true,
    Exported = true,
    ScreenOrientation = ScreenOrientation.Portrait,
    LaunchMode = LaunchMode.SingleTop,
    WindowSoftInputMode = SoftInput.AdjustResize | SoftInput.StateHidden)]
public sealed class MainActivity : Activity
{
    private const int ReqBlePermissions = 1001;
    private const int ReqEnableBluetooth = 1002;
    private const int ReqPostNotifications = 2001;

    private AlarmPreferences _prefs = null!;
    private FrameLayout _rootFrame = null!;
    private LinearLayout _headerBar = null!;
    private LinearLayout _bottomNavBar = null!;
    private TextView _headerTitle = null!;
    private TextView _clockText = null!;

    private readonly View[] _tabViews = new View[5];
    private readonly NavTabButton[] _navTabs = new NavTabButton[5];
    private int _activeTabIndex;

    // Tab 0 — Control (Control Remoto + Panel Tacoma)
    private TextView _stateBadge = null!;
    private LinearLayout _fobModeContainer = null!;
    private ScrollView _classicModeScroll = null!;
    private KeyFobView _keyFobView = null!;

    private TextView _telemetrySub = null!;
    private TacomaHeroView _heroView = null!;
    private HoldActionButtonView _btnLock = null!;
    private HoldActionButtonView _btnUnlock = null!;
    private HoldActionButtonView _btnMute = null!;
    private HoldActionButtonView _btnPanic = null!;
    private HoldActionButtonView _btnTailbox = null!;
    private TextView _footerStatusText = null!;
    private TextView _footerMetaText = null!;

    // Tab 1 — Co-Piloto ESP32 (BLE GATT Fase 2)
    private TextView _esp32StatusText = null!;
    private TextView _esp32ConnectBtn = null!;
    private TextView _esp32TelemetryText = null!;
    private TextView _esp32EventText = null!;
    private Switch _esp32AutoArriveSwitch = null!;
    private Switch _esp32ProximitySwitch = null!;
    private readonly TextView[] _esp32ProxPresetBtns = new TextView[3];
    private TextView _esp32ProxStatusText = null!;
    private readonly List<string> _esp32LogBuffer = new();

    // Tab 2 — Funciones Genius G24 SE + Autoinducción
    private TextView _btn3OptMute = null!;
    private TextView _btn3OptFind = null!;
    private TextView _btn3SummaryText = null!;
    private Switch _autoSwitchTab1 = null!;
    private readonly TextView[] _autoIntervalButtonsTab1 = new TextView[4];
    private TextView _autoNoteTab1 = null!;

    // Tab 3 — Ajustes
    private EditText _esp32MacEdit = null!;
    private EditText _esp32KeyEdit = null!;
    private LinearLayout _profilesListContainer = null!;
    private TextView _deleteProfileBtn = null!;
    private EditText _identityEdit = null!;
    private TextView _framePreviewText = null!;
    private TextView _studyBtn = null!;
    private Switch _shakeSwitch = null!;
    private readonly TextView[] _sensitivityButtons = new TextView[3];
    private Switch _autoSwitchTab3 = null!;
    private readonly TextView[] _autoIntervalButtonsTab3 = new TextView[4];
    private Switch _hapticsSwitch = null!;
    private Switch _soundsSwitch = null!;
    private Switch _tailboxSwitch = null!;
    private Switch _fobLockedCoverSwitch = null!;
    private TextView _fobBtn3OptMute = null!;
    private TextView _fobBtn3OptTailbox = null!;
    private EditText _plateVehicleEdit = null!;
    private EditText _plateYearEdit = null!;
    private EditText _plateNumberEdit = null!;
    private EditText _plateColorEdit = null!;
    private EditText _plateVinEdit = null!;
    private EditText _plateOwnerEdit = null!;
    private EditText _durationEdit = null!;
    private EditText _pauseEdit = null!;
    private EditText _codeLockEdit = null!;
    private EditText _codeUnlockEdit = null!;
    private EditText _codeMuteEdit = null!;
    private EditText _codeFindEdit = null!;
    private EditText _codeTailboxEdit = null!;
    private EditText _codeStudyEdit = null!;
    private EditText _codeFreqEdit = null!;
    private EditText _codeShakeEdit = null!;
    private EditText _codeAutoEdit = null!;

    private static readonly int[] AutoIntervalOptionsSec = { 2, 3, 5, 8 };

    private BluetoothStateReceiver? _btReceiver;
    private readonly Handler _clockHandler = new(Looper.MainLooper!);
    private Action? _clockTick;
    private string _liveStatusMessage = "Listo para transmitir";
    private bool _suppressSwitchEvents;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _prefs = new AlarmPreferences(this);

        BuildLayout();
        SetContentView(_rootFrame);
        UiHelpers.ConfigureEdgeToEdgeSplit(this, _headerBar, _bottomNavBar, 16, 8, 8);

        _keyFobView.SetOpen(!_prefs.FobStartLockedCover, animate: false, playFeedback: false);
        SelectTab(0);
        LoadSettingsValues();
        RequestBlePermissionsIfNeeded();
    }

    protected override void OnStart()
    {
        base.OnStart();
        BleTransmitter.Instance.OnStateChanged += HandleTxStateChanged;
        BleTransmitter.Instance.OnError += HandleTxError;
        BleTransmitter.Instance.OnBurstCompleted += HandleBurstCompleted;

        Esp32GattClient.Instance.OnStateChanged += HandleEsp32StateChanged;
        Esp32GattClient.Instance.OnTelemetryReceived += HandleEsp32Telemetry;
        Esp32GattClient.Instance.OnEventLogReceived += HandleEsp32EventLog;

        _btReceiver = new BluetoothStateReceiver(this);
        RegisterReceiver(_btReceiver, new IntentFilter(BluetoothAdapter.ActionStateChanged));

        StartClockLoop();
    }

    protected override void OnResume()
    {
        base.OnResume();
        ShakeMonitorService.SyncServiceState(this);
        AutoInductionService.SyncServiceState(this);
        Esp32KeepAliveService.SyncServiceState(this);
        if (_prefs.Esp32AutoConnect
            && Esp32GattClient.Instance.State == Esp32ConnectionState.Disconnected
            && BleTransmitter.HasConnectPermission(this)
            && BleTransmitter.IsBluetoothEnabled(this))
        {
            Esp32GattClient.Instance.Connect(this, _prefs.Esp32Mac);
        }
        RefreshAllUi();
        RefreshEsp32Ui();
    }

    protected override void OnStop()
    {
        StopClockLoop();

        BleTransmitter.Instance.OnStateChanged -= HandleTxStateChanged;
        BleTransmitter.Instance.OnError -= HandleTxError;
        BleTransmitter.Instance.OnBurstCompleted -= HandleBurstCompleted;

        Esp32GattClient.Instance.OnStateChanged -= HandleEsp32StateChanged;
        Esp32GattClient.Instance.OnTelemetryReceived -= HandleEsp32Telemetry;
        Esp32GattClient.Instance.OnEventLogReceived -= HandleEsp32EventLog;

        if (_btReceiver is not null)
        {
            try
            {
                UnregisterReceiver(_btReceiver);
            }
            catch
            {
                // Ignora si no estaba registrado.
            }
            _btReceiver = null;
        }

        base.OnStop();
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode == ReqBlePermissions || requestCode == ReqPostNotifications)
        {
            ShakeMonitorService.SyncServiceState(this);
            AutoInductionService.SyncServiceState(this);
            RefreshAllUi();
        }
    }

    private void BuildLayout()
    {
        _rootFrame = new FrameLayout(this);

        var bg = new NovaBackgroundView(this);
        _rootFrame.AddView(bg, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.MatchParent));

        var shell = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical,
        };

        // Top Bar estilo NovaDomos (#1e293b)
        _headerBar = BuildHeaderBar();
        shell.AddView(_headerBar, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent));

        var topDivider = new View(this);
        topDivider.SetBackgroundColor(UiHelpers.CardBorder);
        shell.AddView(topDivider, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Max(1, UiHelpers.Dp(this, 0.75f))));

        // Contenedor central de 5 pestañas
        var tabHost = new FrameLayout(this);
        _tabViews[0] = BuildControlTab();
        _tabViews[1] = WrapInScroll(BuildCopilotTab());
        _tabViews[2] = WrapInScroll(BuildFunctionsTab());
        _tabViews[3] = WrapInScroll(BuildManualTab());
        _tabViews[4] = WrapInScroll(BuildSettingsTab());

        for (int i = 0; i < _tabViews.Length; i++)
        {
            tabHost.AddView(_tabViews[i], new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.MatchParent));
        }

        shell.AddView(tabHost, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            0,
            1f));

        // Bottom Navigation Bar estilo NovaDomos (#0f172a)
        var navDivider = new View(this);
        navDivider.SetBackgroundColor(UiHelpers.CardBorder);
        shell.AddView(navDivider, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Max(1, UiHelpers.Dp(this, 0.75f))));

        _bottomNavBar = BuildBottomNavBar();
        shell.AddView(_bottomNavBar, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent));

        _rootFrame.AddView(shell, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.MatchParent));
    }

    private ScrollView WrapInScroll(View content)
    {
        int dp16 = UiHelpers.Dp(this, 16);
        int dp14 = UiHelpers.Dp(this, 14);
        var scroll = new ScrollView(this)
        {
            FillViewport = true,
            VerticalScrollBarEnabled = false,
        };
        scroll.SetClipToPadding(false);
        content.SetPadding(dp16, dp14, dp16, dp16);
        scroll.AddView(content, new ViewGroup.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent));
        return scroll;
    }

    private LinearLayout BuildHeaderBar()
    {
        var bar = new LinearLayout(this)
        {
            Orientation = Orientation.Horizontal,
        };
        bar.SetGravity(GravityFlags.CenterVertical);
        bar.SetBackgroundColor(UiHelpers.BgHeader);

        _headerTitle = UiHelpers.CreateText(this, "CAR ALARM", 18f, UiHelpers.TextPrimary, UiHelpers.FontBold);
        _headerTitle.LetterSpacing = 0.06f;
        _headerTitle.Click += (_, _) => HandleHeaderVehicleSwitchClick();
        bar.AddView(_headerTitle, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        // .clock-box
        _clockText = UiHelpers.CreateText(this, DateTime.Now.ToString("HH:mm:ss"), 12f, UiHelpers.AccentCyan, UiHelpers.FontMono);
        _clockText.SetPadding(UiHelpers.Dp(this, 10), UiHelpers.Dp(this, 5), UiHelpers.Dp(this, 10), UiHelpers.Dp(this, 5));
        _clockText.Background = UiHelpers.CreateRoundedCard(
            Color.Argb(180, 15, 23, 42),
            UiHelpers.CardBorder,
            10f,
            this,
            1f);
        bar.AddView(_clockText, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));

        return bar;
    }

    private LinearLayout BuildBottomNavBar()
    {
        var nav = new LinearLayout(this)
        {
            Orientation = Orientation.Horizontal,
        };
        nav.SetBackgroundColor(UiHelpers.BgBottomNav);

        (string label, NavIconKind icon)[] items =
        {
            ("Control", NavIconKind.Control),
            ("Co-Piloto", NavIconKind.Copilot),
            ("Funciones", NavIconKind.Functions),
            ("Manual", NavIconKind.Manual),
            ("Ajustes", NavIconKind.Settings),
        };

        for (int i = 0; i < items.Length; i++)
        {
            int idx = i;
            var tabBtn = new NavTabButton(this, items[i].label, items[i].icon);
            tabBtn.Click += (_, _) => SelectTab(idx);
            _navTabs[i] = tabBtn;
            nav.AddView(tabBtn, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        }

        return nav;
    }

    private void SelectTab(int index)
    {
        int next = Math.Clamp(index, 0, _tabViews.Length - 1);
        if (next == 0 && _activeTabIndex == 0 && !_prefs.UseKeyFobHome)
        {
            _prefs.UseKeyFobHome = true;
            RefreshControlMode();
        }

        _activeTabIndex = next;
        for (int i = 0; i < _tabViews.Length; i++)
        {
            _tabViews[i].Visibility = i == _activeTabIndex ? ViewStates.Visible : ViewStates.Gone;
            _navTabs[i].SetSelectedState(i == _activeTabIndex);
        }

        HideSoftKeyboard();
    }

    private void HideSoftKeyboard()
    {
        View? focused = CurrentFocus;
        if (focused is null)
        {
            return;
        }
        var imm = GetSystemService(InputMethodService) as InputMethodManager;
        imm?.HideSoftInputFromWindow(focused.WindowToken, HideSoftInputFlags.None);
        focused.ClearFocus();
    }

    // -------------------------------------------------------------------------
    // TAB 0: CONTROL PRINCIPAL (CONTROL REMOTO + PANEL TACOMA)
    // -------------------------------------------------------------------------
    private FrameLayout BuildControlTab()
    {
        int dp16 = UiHelpers.Dp(this, 16);
        int dp14 = UiHelpers.Dp(this, 14);
        int dp12 = UiHelpers.Dp(this, 12);
        int dp10 = UiHelpers.Dp(this, 10);
        int dp6 = UiHelpers.Dp(this, 6);
        int dp4 = UiHelpers.Dp(this, 4);

        var modeHost = new FrameLayout(this);

        // --- MODO A: Control Remoto Físico Interactivo (pantalla completa limpia) ---
        _fobModeContainer = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical,
        };
        _fobModeContainer.SetPadding(dp4, dp4, dp4, dp4);

        _keyFobView = new KeyFobView(this);
        _keyFobView.LockTriggered += (_, _) => SendSingleCommand(_prefs.LockCode, "Armar alarma", FeedbackPattern.Lock, lightFlashes: 1);
        _keyFobView.UnlockTriggered += (_, _) => SendSingleCommand(_prefs.UnlockCode, "Desarmar alarma", FeedbackPattern.Unlock, lightFlashes: 2);
        _keyFobView.Button3Triggered += (_, _) =>
        {
            if (_prefs.FobButton3UseTailbox)
            {
                SendSingleCommand(_prefs.TailboxCode, "Canal 2 / Cajuela", FeedbackPattern.HoldTick, lightFlashes: 2);
            }
            else
            {
                TriggerSmartSilentMacro();
            }
        };
        _keyFobView.PanicTriggered += (_, _) => SendSingleCommand(_prefs.FindCarCode, "Pánico / Buscar", FeedbackPattern.Panic, lightFlashes: 5);
        _keyFobView.BleIndicatorClicked += (_, _) => HandleBtPillClick();
        _keyFobView.AutoInductionClicked += (_, _) => ToggleAutoInductionFromFob();
        _keyFobView.SilentArmClicked += (_, _) => TriggerSilentArmMacro();
        _keyFobView.OpenTacomaPanelRequested += (_, _) =>
        {
            _prefs.UseKeyFobHome = false;
            RefreshControlMode();
        };
        _keyFobView.CoverStateChanged += (_, isOpen) =>
        {
            if (!BleTransmitter.Instance.IsTransmitting)
            {
                _liveStatusMessage = isOpen
                    ? "Control listo · Llave desplegada"
                    : "Tapa cerrada · Seguro anti-toques activo";
                RefreshFooter();
            }
        };
        _fobModeContainer.AddView(_keyFobView, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        modeHost.AddView(_fobModeContainer, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        // --- MODO B: Panel Clásico Tacoma '97 ---
        _classicModeScroll = new ScrollView(this)
        {
            FillViewport = true,
            VerticalScrollBarEnabled = false,
        };
        _classicModeScroll.SetClipToPadding(false);

        var col = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical,
        };
        col.SetPadding(dp16, dp10, dp16, dp14);

        TextView backToFobBtn = CreateActionPillButton("‹ Volver al Control Remoto", UiHelpers.AccentCyan, () =>
        {
            _prefs.UseKeyFobHome = true;
            RefreshControlMode();
        });
        col.AddView(backToFobBtn, MarginBottom(10));

        // Hero Glass Card
        var heroCard = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical,
        };
        heroCard.SetGravity(GravityFlags.CenterHorizontal);
        heroCard.SetPadding(dp14, dp12, dp14, dp12);
        heroCard.Background = UiHelpers.CreateGlassCard(this, cornerDp: 20f);

        _stateBadge = UiHelpers.CreateText(this, "LISTA · SIN COMANDO", 11.5f, UiHelpers.AccentCyan, UiHelpers.FontBold);
        _stateBadge.LetterSpacing = 0.05f;
        _stateBadge.SetPadding(dp14, dp6, dp14, dp6);
        _stateBadge.Gravity = GravityFlags.Center;
        heroCard.AddView(_stateBadge, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));

        _heroView = new TacomaHeroView(this);
        var heroLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiHelpers.Dp(this, 194));
        heroLp.SetMargins(0, dp6, 0, dp6);
        heroCard.AddView(_heroView, heroLp);

        _telemetrySub = UiHelpers.CreateText(this, "Enlace RF unidireccional · Canal 37 · 0xFFF0", 11.5f, UiHelpers.TextSecondary, UiHelpers.FontRegular);
        _telemetrySub.Gravity = GravityFlags.Center;
        heroCard.AddView(_telemetrySub, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        col.AddView(heroCard, MarginBottom(14));

        // Grid 2x2 Comandos Base
        int btnHeight = UiHelpers.Dp(this, 122);

        _btnLock = new HoldActionButtonView(this, ButtonIconKind.Lock, UiHelpers.AccentDanger, "BLOQUEAR", "Seguros + Motor", requireHold: false, "B1 · 0x80");
        _btnLock.ActionTriggered += (_, _) => SendSingleCommand(_prefs.LockCode, "Armar alarma", FeedbackPattern.Lock, lightFlashes: 1);

        _btnUnlock = new HoldActionButtonView(this, ButtonIconKind.Unlock, UiHelpers.AccentEmerald, "DESBLOQUEAR", "Abrir seguros", requireHold: false, "B2 · 0x40");
        _btnUnlock.ActionTriggered += (_, _) => SendSingleCommand(_prefs.UnlockCode, "Desarmar alarma", FeedbackPattern.Unlock, lightFlashes: 2);

        col.AddView(CreateTwoColumnRow(_btnLock, _btnUnlock, btnHeight), MarginBottom(10));

        _btnMute = new HoldActionButtonView(this, ButtonIconKind.Mute, UiHelpers.AccentAmber, "SILENCIO (*)", "Silencio inteligente", requireHold: false, "B3→B1/B2");
        _btnMute.ActionTriggered += (_, _) => TriggerSmartSilentMacro();

        _btnPanic = new HoldActionButtonView(this, ButtonIconKind.Panic, Color.Rgb(251, 146, 60), "PÁNICO / BUSCAR", "Mantén 0.6 s", requireHold: true, "0x10");
        _btnPanic.ActionTriggered += (_, _) => SendSingleCommand(_prefs.FindCarCode, "Pánico / Buscar", FeedbackPattern.Panic, lightFlashes: 5);

        col.AddView(CreateTwoColumnRow(_btnMute, _btnPanic, btnHeight), MarginBottom(10));

        // Botón opcional Canal 2 / Cajuela
        _btnTailbox = new HoldActionButtonView(this, ButtonIconKind.Tailbox, UiHelpers.AccentCyan, "CANAL 2 / CAJUELA", "Mantén 0.6 s", requireHold: true, "B4 · 0x30");
        _btnTailbox.ActionTriggered += (_, _) => SendSingleCommand(_prefs.TailboxCode, "Canal 2 / Cajuela", FeedbackPattern.HoldTick, lightFlashes: 2);
        col.AddView(_btnTailbox, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiHelpers.Dp(this, 96)) { BottomMargin = dp10 });

        // Card estado inferior (.glass-card)
        var statusCard = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical,
        };
        statusCard.SetPadding(dp14, dp10, dp14, dp10);
        statusCard.Background = UiHelpers.CreateGlassCard(this, cornerDp: 16f);

        _footerStatusText = UiHelpers.CreateText(this, "Listo para transmitir", 12.5f, UiHelpers.TextPrimary, UiHelpers.FontMedium);
        _footerMetaText = UiHelpers.CreateText(this, "ID: 677C897F03 · Agitar: OFF · Auto: OFF", 11f, UiHelpers.TextSecondary, UiHelpers.FontMono);
        _footerMetaText.SetPadding(0, UiHelpers.Dp(this, 3), 0, 0);

        statusCard.AddView(_footerStatusText);
        statusCard.AddView(_footerMetaText);
        col.AddView(statusCard);

        _classicModeScroll.AddView(col, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        modeHost.AddView(_classicModeScroll, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        return modeHost;
    }

    // -------------------------------------------------------------------------
    // TAB 1: FUNCIONES GENIUS G24 SE + AUTOINDUCCIÓN 0xE0
    // -------------------------------------------------------------------------
    private LinearLayout BuildCopilotTab()
    {
        int dp6 = UiHelpers.Dp(this, 6);
        int dp8 = UiHelpers.Dp(this, 8);
        int dp10 = UiHelpers.Dp(this, 10);

        var col = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical,
        };

        // 1. Enlace BLE GATT + Telemetria en vivo
        LinearLayout cardLink = CreateSectionCard("CO-PILOTO ESP32 · TELEMETRÍA EN VIVO", UiHelpers.AccentEmerald);
        var espTopRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        espTopRow.SetGravity(GravityFlags.CenterVertical);

        _esp32StatusText = UiHelpers.CreateText(this, "Desconectado", 12.5f, UiHelpers.TextSecondary, UiHelpers.FontMedium);
        espTopRow.AddView(_esp32StatusText, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        _esp32ConnectBtn = CreateActionPillButton("Conectar", UiHelpers.AccentEmerald, ToggleEsp32Connection);
        espTopRow.AddView(_esp32ConnectBtn, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        cardLink.AddView(espTopRow);

        _esp32TelemetryText = UiHelpers.CreateText(this, "Conecta a TacomaAlarm-ESP32 para ver batería, puertas, cofre, ignición, temperatura y RSSI en vivo.", 11.5f, UiHelpers.AccentCyan, UiHelpers.FontMono);
        _esp32TelemetryText.SetPadding(dp10, dp8, dp10, dp8);
        _esp32TelemetryText.Background = UiHelpers.CreateRoundedCard(Color.Argb(200, 11, 17, 33), UiHelpers.CardBorder, 10f, this);
        var telLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        telLp.SetMargins(0, dp8, 0, 0);
        cardLink.AddView(_esp32TelemetryText, telLp);
        col.AddView(cardLink, MarginBottom(12));

        // 2. Panel de Reles K1..K4 (2x2)
        LinearLayout cardRelays = CreateSectionCard("SALIDAS AISLADAS · RELÉS K1–K4", UiHelpers.AccentCyan);
        cardRelays.AddView(CreateBodyText("Control directo independiente de la central Genius (cierre de seguros sin armar alarma, luces y salida auxiliar)."));

        var rRow1 = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        rRow1.AddView(CreateActionPillButton("🔒 Solo Seguros (K1)", UiHelpers.AccentCyan, () => SendEsp32Action(Esp32Command.LockDoorsOnly, "Cerrar solo seguros")), CreateRowWeightParams(0, 4));
        rRow1.AddView(CreateActionPillButton("🔓 Abrir Seguros (K2)", UiHelpers.AccentEmerald, () => SendEsp32Action(Esp32Command.UnlockDoorsOnly, "Abrir solo seguros")), CreateRowWeightParams(4, 0));
        cardRelays.AddView(rRow1, MarginBottom(8));

        var rRow2 = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        rRow2.AddView(CreateActionPillButton("💡 Luces Bienv. (K3)", UiHelpers.AccentAmber, () => SendEsp32Action(Esp32Command.FlashLights, "Luces de bienvenida")), CreateRowWeightParams(0, 4));
        rRow2.AddView(CreateActionPillButton("⚡ Auxiliar (K4)", Color.Rgb(192, 132, 252), () => SendEsp32Action(Esp32Command.AuxPulse, "Pulso salida auxiliar K4")), CreateRowWeightParams(4, 0));
        cardRelays.AddView(rRow2);
        col.AddView(cardRelays, MarginBottom(12));

        // 3. Enlace Casa / NovaDomos (ESP-NOW)
        LinearLayout cardNova = CreateSectionCard("ENLACE NOVADOMOS · ESP-NOW", Color.Rgb(56, 189, 248));
        cardNova.AddView(CreateBodyText("Envía avisos cifrados (HMAC-256) directamente a tu centralita NovaDomos en casa sin usar internet ni SIM 4G."));

        var arriveBtn = CreateActionPillButton("🏠 LLEGANDO A CASA (AVISO MANUAL)", Color.Rgb(56, 189, 248), () => SendEsp32Action(Esp32Command.ArrivingHome, "Aviso Llegando a Casa → NovaDomos"));
        cardNova.AddView(arriveBtn, MarginBottom(8));

        _esp32AutoArriveSwitch = CreateSwitchRow(
            cardNova,
            "Aviso automático al llegar",
            "Envía 'Llegando a casa' al acercarse con Ignición ON (defecto: OFF / solo manual)").SwitchControl;
        _esp32AutoArriveSwitch.CheckedChange += (_, e) =>
        {
            if (_suppressSwitchEvents) return;
            if (Esp32GattClient.Instance.State != Esp32ConnectionState.Connected)
            {
                SetSwitchCheckedSafely(_esp32AutoArriveSwitch, !e.IsChecked);
                Toast.MakeText(this, "Conecta primero a la ESP32 para cambiar este ajuste", ToastLength.Short)?.Show();
                return;
            }
            SendEsp32Action(Esp32Command.SetAutoArrive, e.IsChecked ? "Auto-aviso al llegar: ON" : "Auto-aviso al llegar: OFF (solo manual)", (byte)(e.IsChecked ? 1 : 0));
        };
        col.AddView(cardNova, MarginBottom(12));

        // 3B. Proximidad Manos Libres Real por RSSI (Solo Seguros, bloqueada con Ignicion ON)
        LinearLayout cardProx = CreateSectionCard("PROXIMIDAD MANOS LIBRES · RSSI", UiHelpers.AccentEmerald);
        _esp32ProximitySwitch = CreateSwitchRow(
            cardProx,
            "Abrir / Cerrar Solo Seguros por cercanía",
            "Usa RSSI suavizado con histéresis. Se bloquea automáticamente si Ignición está ON.").SwitchControl;
        _esp32ProximitySwitch.CheckedChange += (_, e) =>
        {
            if (_suppressSwitchEvents) return;
            _prefs.Esp32ProximityEnabled = e.IsChecked;
            RefreshEsp32ProximityUi();
        };

        cardProx.AddView(CreateLabelText("Sensibilidad de distancia (Abrir / Cerrar):"));
        var proxRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        proxRow.SetPadding(0, dp6, 0, dp6);
        string[] proxLabels = { "Cerca (-60/-80)", "Normal (-65/-85)", "Amplia (-72/-90)" };
        for (int i = 0; i < 3; i++)
        {
            int presetIdx = i;
            _esp32ProxPresetBtns[i] = CreatePillToggleButton(proxLabels[i], () =>
            {
                _prefs.Esp32ProximityPreset = presetIdx;
                RefreshEsp32ProximityUi();
            });
            proxRow.AddView(_esp32ProxPresetBtns[i], CreateRowWeightParams(i == 0 ? 0 : 3, i == 2 ? 0 : 3));
        }
        cardProx.AddView(proxRow);

        _esp32ProxStatusText = UiHelpers.CreateText(this, "Proximidad RSSI: OFF (control 100% manual)", 11f, UiHelpers.TextSecondary, UiHelpers.FontMono);
        cardProx.AddView(_esp32ProxStatusText);
        col.AddView(cardProx, MarginBottom(12));

        // 4. Bitacora LittleFS + Mantenimiento OTA
        LinearLayout cardLog = CreateSectionCard("BITÁCORA LITTLEFS & MANTENIMIENTO", UiHelpers.AccentAmber);
        _esp32EventText = UiHelpers.CreateText(this, "Último evento: —", 11f, UiHelpers.TextSecondary, UiHelpers.FontMono);
        _esp32EventText.SetPadding(dp10, dp8, dp10, dp8);
        _esp32EventText.Background = UiHelpers.CreateRoundedCard(Color.Argb(200, 11, 17, 33), UiHelpers.CardBorder, 10f, this);
        cardLog.AddView(_esp32EventText, MarginBottom(8));

        var logBtnRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        logBtnRow.AddView(CreateActionPillButton("📜 Historial", UiHelpers.AccentCyan, () =>
        {
            _esp32LogBuffer.Clear();
            SendEsp32Action(Esp32Command.GetLog, "Cargando historial LittleFS...");
        }), CreateRowWeightParams(0, 3));
        logBtnRow.AddView(CreateActionPillButton("🧹 Limpiar", UiHelpers.TextSecondary, () =>
        {
            _esp32LogBuffer.Clear();
            _esp32EventText.Text = "Historial limpiado.";
            SendEsp32Action(Esp32Command.ClearLog, "Historial LittleFS borrado");
        }), CreateRowWeightParams(3, 3));
        logBtnRow.AddView(CreateActionPillButton("📶 OTA (3m)", UiHelpers.AccentAmber, () => SendEsp32Action(Esp32Command.StartOta, "Portal OTA Wi-Fi (3 min)", 3)), CreateRowWeightParams(3, 0));
        cardLog.AddView(logBtnRow);
        col.AddView(cardLog, MarginBottom(12));

        return col;
    }

    private LinearLayout BuildFunctionsTab()
    {
        var col = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical,
        };

        // Card selector de byte para Botón 3 (*)
        LinearLayout cardMap = CreateSectionCard("MACROS SECUENCIALES · GENIUS G24 SE", UiHelpers.AccentCyan);
        cardMap.AddView(CreateBodyText(
            "Las funciones avanzadas del manual se ejecutan enviando secuencias exactas de los botones B1..B4 con pausa intermedia configurable en Ajustes."));

        cardMap.AddView(CreateLabelText("Código BLE asignado a Botón 3 (*) en tu receptor:"));
        var segRow = new LinearLayout(this)
        {
            Orientation = Orientation.Horizontal,
        };
        segRow.SetPadding(0, UiHelpers.Dp(this, 4), 0, UiHelpers.Dp(this, 6));

        _btn3OptMute = CreatePillToggleButton("0x20 · Mute (*)", () =>
        {
            _prefs.Btn3UseFindCode = false;
            _prefs.SaveActiveProfileFromCurrentPrefs();
            RefreshBtn3Selector();
            RefreshVehicleProfilesUi();
        });
        _btn3OptFind = CreatePillToggleButton("0x10 · Find (*)", () =>
        {
            _prefs.Btn3UseFindCode = true;
            _prefs.SaveActiveProfileFromCurrentPrefs();
            RefreshBtn3Selector();
            RefreshVehicleProfilesUi();
        });

        segRow.AddView(_btn3OptMute, CreateRowWeightParams(0, 4));
        segRow.AddView(_btn3OptFind, CreateRowWeightParams(4, 0));
        cardMap.AddView(segRow);

        _btn3SummaryText = UiHelpers.CreateText(this, string.Empty, 11f, UiHelpers.AccentCyan, UiHelpers.FontMono);
        cardMap.AddView(_btn3SummaryText);
        col.AddView(cardMap, MarginBottom(12));

        // Grid de 8 acciones del manual G24 SE
        int cardH = UiHelpers.Dp(this, 114);

        var bSilentArm = new HoldActionButtonView(this, ButtonIconKind.SilentLock, UiHelpers.AccentAmber, "ARMAR SILENCIO", "Sin sirena", requireHold: false, "B3→B1");
        bSilentArm.ActionTriggered += (_, _) => TriggerSilentArmMacro();

        var bSilentDisarm = new HoldActionButtonView(this, ButtonIconKind.SilentUnlock, UiHelpers.AccentEmerald, "DESARMAR SILENCIO", "Sin sirena", requireHold: false, "B3→B2");
        bSilentDisarm.ActionTriggered += (_, _) => TriggerSilentDisarmMacro();
        col.AddView(CreateTwoColumnRow(bSilentArm, bSilentDisarm, cardH), MarginBottom(10));

        var bNoShock = new HoldActionButtonView(this, ButtonIconKind.ShieldOff, UiHelpers.AccentCyan, "SIN IMPACTO", "Excluye sensor golpe", requireHold: false, "B1→B3");
        bNoShock.ActionTriggered += (_, _) =>
        {
            int dur = _prefs.SendDurationMs;
            int pause = _prefs.MacroStepPauseMs;
            SendMacroSequence(
                AlarmStateNames.Armed,
                "Armada sin sensor impacto (B1→B3)",
                new[]
                {
                    new CommandStep(_prefs.LockCode, dur, pause),
                    new CommandStep(ActiveBtn3Code, dur),
                },
                FeedbackPattern.Lock,
                lightFlashes: 1);
        };

        var bNoZones = new HoldActionButtonView(this, ButtonIconKind.DoorOff, UiHelpers.AccentCyan, "SIN IMPACTO/PUERTAS", "Anula sensores zona", requireHold: false, "B1→B2");
        bNoZones.ActionTriggered += (_, _) =>
        {
            int dur = _prefs.SendDurationMs;
            int pause = _prefs.MacroStepPauseMs;
            SendMacroSequence(
                AlarmStateNames.Armed,
                "Armada sin impacto/puertas (B1→B2)",
                new[]
                {
                    new CommandStep(_prefs.LockCode, dur, pause),
                    new CommandStep(_prefs.UnlockCode, dur),
                },
                FeedbackPattern.Lock,
                lightFlashes: 1);
        };
        col.AddView(CreateTwoColumnRow(bNoShock, bNoZones, cardH), MarginBottom(10));

        var bDoubleUnlock = new HoldActionButtonView(this, ButtonIconKind.DoubleUnlock, UiHelpers.AccentEmerald, "DOBLE PULSO ABRIR", "Desarme + 2º pulso", requireHold: false, "B2→B2");
        bDoubleUnlock.ActionTriggered += (_, _) =>
        {
            int dur = _prefs.SendDurationMs;
            int pause = _prefs.MacroStepPauseMs;
            SendMacroSequence(
                AlarmStateNames.Disarmed,
                "Desarme + doble pulso (B2→B2)",
                new[]
                {
                    new CommandStep(_prefs.UnlockCode, dur, pause),
                    new CommandStep(_prefs.UnlockCode, dur),
                },
                FeedbackPattern.Unlock,
                lightFlashes: 2);
        };

        var bValet = new HoldActionButtonView(this, ButtonIconKind.Valet, UiHelpers.AccentViolet, "MODO VALET", "Mantén · Ign OFF", requireHold: true, "B2→B3 3s");
        bValet.ActionTriggered += (_, _) =>
        {
            int dur = _prefs.SendDurationMs;
            int pause = _prefs.MacroStepPauseMs;
            SendMacroSequence(
                AlarmStateNames.Valet,
                "Modo Valet (B2→B3 3s)",
                new[]
                {
                    new CommandStep(_prefs.UnlockCode, dur, pause),
                    new CommandStep(ActiveBtn3Code, 3000),
                },
                FeedbackPattern.HoldTick,
                lightFlashes: 2);
        };
        col.AddView(CreateTwoColumnRow(bDoubleUnlock, bValet, cardH), MarginBottom(10));

        var bCh2 = new HoldActionButtonView(this, ButtonIconKind.Channel2, UiHelpers.AccentAmber, "CANAL 2 (3 s)", "Mantén · Salida gris", requireHold: true, "B4 · 3s");
        bCh2.ActionTriggered += (_, _) =>
        {
            SendSingleBurstWithDuration(_prefs.TailboxCode, 3000, "Canal 2 (3 s)", AlarmStateNames.Disarmed, updateState: false, FeedbackPattern.HoldTick, lightFlashes: 2);
        };

        var bCarFinder = new HoldActionButtonView(this, ButtonIconKind.Search, UiHelpers.AccentCyan, "BUSCAR (ARMADA)", "10 destellos y avisos", requireHold: false, "B1 ARM");
        bCarFinder.ActionTriggered += (_, _) =>
        {
            SendSingleBurstWithDuration(_prefs.LockCode, _prefs.SendDurationMs, "Buscador de vehículo", AlarmStateNames.Armed, updateState: false, FeedbackPattern.Lock, lightFlashes: 5);
        };
        col.AddView(CreateTwoColumnRow(bCh2, bCarFinder, cardH), MarginBottom(12));

        // Tarjeta opcional: Proximidad / Autoinducción BLE (0xE0)
        LinearLayout autoCard = CreateSectionCard("PROXIMIDAD / AUTOINDUCCIÓN BLE (OPCIONAL)", UiHelpers.AccentViolet);
        (_autoSwitchTab1, _) = CreateSwitchRow(
            autoCard,
            "Autoinducción periódica (0xE0)",
            "Equivalente exacto al modo auto_unlock de CarAlarm.apk (500 ms cada intervalo). Mutuamente excluyente con Agitar.");
        _autoSwitchTab1.CheckedChange += HandleAutoInductionSwitchChanged;

        autoCard.AddView(CreateLabelText("Intervalo de emisión (segundos):"));
        var intRow = new LinearLayout(this)
        {
            Orientation = Orientation.Horizontal,
        };
        intRow.SetPadding(0, UiHelpers.Dp(this, 4), 0, UiHelpers.Dp(this, 8));
        for (int i = 0; i < AutoIntervalOptionsSec.Length; i++)
        {
            int sec = AutoIntervalOptionsSec[i];
            TextView pill = CreatePillToggleButton($"{sec} s", () => SetAutoIntervalSec(sec));
            _autoIntervalButtonsTab1[i] = pill;
            intRow.AddView(pill, CreateRowWeightParams(i == 0 ? 0 : 3, i == AutoIntervalOptionsSec.Length - 1 ? 0 : 3));
        }
        autoCard.AddView(intRow);

        _autoNoteTab1 = CreateBodyText(
            "Nota técnica real: En Modo 1 (solo anunciante BLE unidireccional), Android NO mide distancia ni RSSI del módulo. El desbloqueo al acercarte o bloqueo al alejarte ocurrirá únicamente si el receptor BLE instalado en tu Tacoma soporta 0xE0; de lo contrario requiere un ESP32 con RSSI/GATT (Fase 2).");
        _autoNoteTab1.SetTextColor(UiHelpers.AccentAmber);
        autoCard.AddView(_autoNoteTab1);
        col.AddView(autoCard, MarginBottom(12));

        // Tarjeta informativa honesta sobre combos simultáneos
        LinearLayout limitCard = CreateSectionCard("LÍMITE DEL PROTOCOLO BLE UNIDIRECCIONAL", UiHelpers.AccentDanger);
        limitCard.AddView(CreateBodyText(
            "• Anti-asalto por control (Botón 1 + Botón 2 simultáneos por 3 s con Ignición ON) y Canal 3 (Botón 3 + Botón 4 simultáneos) no pueden codificarse en una trama de 1 byte.\n• La alarma Genius 2B solo activa Valet si la ignición está en OFF y desarmada.\n• Solo seguros sin alarma: con Ignición OFF en modo normal no existe código directo (B1 siempre arma). Solo puedes operar seguros sin alarma estando en Modo Valet (LED fijo, pág. 12) o con Ignición ON (págs. 3–4 y 9). El manual cita Valet como B2→B3 3s (págs. 5/21) y B4→B3 3s (págs. 3/12)."));
        col.AddView(limitCard);

        RefreshBtn3Selector();
        return col;
    }

    // -------------------------------------------------------------------------
    // TAB 2: MANUAL GENIUS G24 SE V3
    // -------------------------------------------------------------------------
    private LinearLayout BuildManualTab()
    {
        var col = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical,
        };

        LinearLayout fobGuideCard = CreateSectionCard("USO DEL CONTROL REMOTO", UiHelpers.AccentCyan);
        fobGuideCard.AddView(CreateBodyText(
            "• Tapa segura grabada: Pulsa el botón circular metálico superior derecho (o desliza la tapa hacia abajo) para desplegar la llave tipo navaja y desbloquear los 4 botones.\n"
            + "• LED superior: Rojo = Armada · Verde = Desarmada · Ámbar = Silencio · Violeta = Valet · Cyan = Lista / Transmitiendo.\n"
            + "• Botones laterales superiores: Izquierda = Bluetooth (verde listo, rojo apagado, ámbar permisos) · Derecha = Desplegar/guardar llave.\n"
            + "• Botones laterales inferiores: Izquierda = Autoinducción BLE 0xE0 (violeta = ON) · Derecha = Armado Silencioso rápido (B3→B1 en ámbar).\n"
            + "• Botones centrales: Candado cerrado (0x80), Candado abierto (0x40), Silencio inteligente (B3→B1/B2 con 0x10) o Canal 2 (configurable en Ajustes) y Claxon rojo (mantén 0.6 s para Pánico/Buscar).\n"
            + "• Vista clásica: Usa el botón «PANEL TACOMA ›» en la base de la tapa cerrada para abrir el panel con la camioneta y telemetría."));
        col.AddView(fobGuideCard, MarginBottom(12));

        LinearLayout pairCard = CreateSectionCard("EMPAREJAR NUEVA ALARMA BLE COMPATIBLE", UiHelpers.AccentEmerald);
        pairCard.AddView(CreateBodyText(
            "Requisito: la alarma debe incluir un módulo receptor BLE compatible (XN297 / Canal 37, tipo CarAlarm.apk / Steelmate / ZuoDun).\n\n"
            + "1. Prepara una Identidad RF: En Ajustes → Perfiles de vehículos toca «+ Nuevo vehículo» (genera un ID aleatorio de 10 dígitos hex para no interferir con tu otro auto), o genera uno con «Nuevo ID» y toca «Guardar ID». Si quieres heredar una alarma ya emparejada en otro teléfono, copia su mismo ID de 10 hex sin re-emparejar.\n"
            + "2. Activa aprendizaje en el vehículo: En módulo BLE universal, mantén su botón físico Study/Learn según su manual; en alarma Genius G24 SE, pasa Ignición a ON y presiona Reset 5 veces en ≤ 5 s (sonará 1 tono largo).\n"
            + "3. Transmite emparejamiento: En Ajustes mantén presionado «MANTÉN PRESIONADO: MODO ESTUDIO (0x17)» por 2–3 s hasta confirmar. Si el receptor memoriza con Botón 1, presiona Bloquear (0x80). (Usa «Enviar Freq (0x14)» solo si el receptor lo pide).\n"
            + "4. Finaliza y valida: Pasa Ignición a OFF (o espera 10 s), prueba Bloquear/Desbloquear y verifica en Funciones si Botón 3 (*) responde a 0x10 o 0x20."));
        col.AddView(pairCard, MarginBottom(12));

        LinearLayout ledCard = CreateSectionCard("DIAGNÓSTICO DE LED EN TABLERO (PÁG. 13)", UiHelpers.AccentCyan);
        AddBadgeInfoRow(ledCard, "APAGADO", "Alarma desarmada.", UiHelpers.TextSecondary);
        AddBadgeInfoRow(ledCard, "FIJO", "Modo Valet activo (sistema de protección deshabilitado).", UiHelpers.AccentViolet);
        AddBadgeInfoRow(ledCard, "LENTO", "Alarma armada y vigilando.", UiHelpers.AccentDanger);
        AddBadgeInfoRow(ledCard, "RÁPIDO", "Armado o rearmado automático (30 s tras desarmar sin abrir puerta).", UiHelpers.AccentAmber);
        AddBadgeInfoRow(ledCard, "1 DESTELLO", "Alarma fue disparada por Ignición (+12V).", UiHelpers.AccentCyan);
        AddBadgeInfoRow(ledCard, "3 DESTELLOS", "Alarma fue disparada por Puertas.", UiHelpers.AccentCyan);
        AddBadgeInfoRow(ledCard, "4 DESTELLOS", "Alarma fue disparada por sensor de Impacto o módulo opcional.", UiHelpers.AccentCyan);
        col.AddView(ledCard, MarginBottom(12));

        LinearLayout resetCard = CreateSectionCard("EMERGENCIA · SWITCH RESET / VALET (PÁGS. 11–12)", UiHelpers.AccentAmber);
        resetCard.AddView(CreateBodyText(
            "• Desarme manual sin control: Abre puerta (sonará la sirena), pon Ignición ON, presiona el botón físico Reset las veces del PIN (fábrica = 1) dentro de los primeros 10 s y espera 3 s.\n"
            + "• Desactivar Anti-asalto: Antes de 70 s basta presionar Reset 1 vez. Después de 70 s requiere Ignición ON + PIN en Reset.\n"
            + "• Modo Valet desde el auto: Con Ignición ON, mantén Reset 3 s hasta que el LED quede encendido fijo."));
        col.AddView(resetCard, MarginBottom(12));

        LinearLayout progCard = CreateSectionCard("PROGRAMACIÓN Y JUMPERS G24 SE (PÁGS. 13–17)", UiHelpers.AccentEmerald);
        progCard.AddView(CreateBodyText(
            "• Memorizar controles (hasta 4): Ignición ON -> Presionar Reset 5 veces en ≤ 5 s (confirmación: 1 tono largo + 1 corto) -> Presionar Botón 1 de cada control.\n"
            + "• Menú 15 funciones por software: Ignición ON y luego OFF -> Reset 5 veces en ≤ 7 s -> Reset selecciona función, B1/B2 cambia estado.\n"
            + "• Jumpers físicos: J1 Armado automático · J2 1 o 2 pulsos de apertura · J3 Polaridad puertas (-/+) · J4 Anti-asalto por Ignición."));
        col.AddView(progCard, MarginBottom(12));

        LinearLayout wireCard = CreateSectionCard("CABLEADO GENIUS SERIE 2B G24 SE V3 (PÁG. 18)", UiHelpers.AccentViolet);
        AddBadgeInfoRow(wireCard, "ROJO", "+12V Alimentación principal constante.", UiHelpers.AccentDanger);
        AddBadgeInfoRow(wireCard, "NEGRO", "Masa / Tierra de chasis (-).", UiHelpers.TextSecondary);
        AddBadgeInfoRow(wireCard, "AMARILLO", "+12V Bajo llave (Ignición ON).", UiHelpers.AccentAmber);
        AddBadgeInfoRow(wireCard, "BLANCO", "Salida (+) destello de luces laterales / cuartos.", UiHelpers.TextPrimary);
        AddBadgeInfoRow(wireCard, "CAFÉ", "Salida (+) Sirena electrónica.", UiHelpers.AccentAmber);
        AddBadgeInfoRow(wireCard, "VERDE / AZUL", "Verde: pulso (-) Cerrar seguros · Azul: pulso (-) Abrir seguros.", UiHelpers.AccentCyan);
        AddBadgeInfoRow(wireCard, "NARANJA", "(-) 250 mA Corte de motor al armar (relé normalmente cerrado).", UiHelpers.AccentDanger);
        AddBadgeInfoRow(wireCard, "VERDE/NEGRO", "Entrada disparo (-) sensores de puertas.", UiHelpers.AccentEmerald);
        AddBadgeInfoRow(wireCard, "AZUL/NEGRO", "Entrada (-) capó / maletera.", UiHelpers.AccentCyan);
        AddBadgeInfoRow(wireCard, "AZUL/BLANCO", "Entrada (-) puerta para disparo de anti-asalto.", UiHelpers.AccentCyan);
        AddBadgeInfoRow(wireCard, "GRIS / CAFÉ-NEG", "Gris: (-) 250 mA Canal 2 · Café/Negro: (-) 250 mA Canal 3.", UiHelpers.AccentViolet);
        col.AddView(wireCard);

        return col;
    }

    // -------------------------------------------------------------------------
    // TAB 3: AJUSTES COMPLETOS
    // -------------------------------------------------------------------------
    private LinearLayout BuildSettingsTab()
    {
        int dp8 = UiHelpers.Dp(this, 8);
        int dp12 = UiHelpers.Dp(this, 12);
        int dp14 = UiHelpers.Dp(this, 14);

        var col = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical,
        };

        // 0. Perfiles de Vehículos (multi-auto)
        LinearLayout cardProfiles = CreateSectionCard("PERFILES DE VEHÍCULOS", UiHelpers.AccentEmerald);
        cardProfiles.AddView(CreateBodyText(
            "Cada perfil guarda su propia Identidad RF (10 hex), datos grabados en la tapa del control y código de Botón 3 (*)."));

        _profilesListContainer = new LinearLayout(this) { Orientation = Orientation.Vertical };
        cardProfiles.AddView(_profilesListContainer);

        var profileBtnRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        profileBtnRow.SetPadding(0, dp8, 0, 0);
        profileBtnRow.AddView(CreateActionPillButton("+ Nuevo vehículo", UiHelpers.AccentEmerald, CreateNewVehicleProfileFromUi), CreateRowWeightParams(0, 4));
        _deleteProfileBtn = CreateActionPillButton("Eliminar activo", UiHelpers.AccentDanger, ConfirmDeleteActiveProfile);
        profileBtnRow.AddView(_deleteProfileBtn, CreateRowWeightParams(4, 0));
        cardProfiles.AddView(profileBtnRow);
        col.AddView(cardProfiles, MarginBottom(12));

        // 0.5 Co-piloto ESP32 (Fase 2 BLE GATT)
        LinearLayout cardEspCfg = CreateSectionCard("CO-PILOTO ESP32 · BLE GATT (FASE 2)", UiHelpers.AccentCyan);
        cardEspCfg.AddView(CreateLabelText("MAC BLE de la ESP32 (defecto: 20:50:0D:DA:45:FE, o vacía para escanear):"));
        _esp32MacEdit = CreateStyledEditText(Esp32Protocol.DefaultEsp32Mac, InputTypes.TextFlagCapCharacters | InputTypes.TextFlagNoSuggestions, 17);
        cardEspCfg.AddView(_esp32MacEdit);

        cardEspCfg.AddView(CreateLabelText("Llave HMAC-SHA256 (64 hex opcional en banco; obligatoria en modo estricto):"));
        _esp32KeyEdit = CreateStyledEditText("Vacío = modo banco sin firma", InputTypes.TextFlagCapCharacters | InputTypes.TextFlagNoSuggestions, 64);
        cardEspCfg.AddView(_esp32KeyEdit);

        var espCfgBtns = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        espCfgBtns.SetPadding(0, dp8, 0, 0);
        espCfgBtns.AddView(CreateActionPillButton("📋 Pegar llave", UiHelpers.AccentCyan, PasteEsp32KeyFromClipboard), CreateRowWeightParams(0, 3));
        espCfgBtns.AddView(CreateActionPillButton("Guardar ESP32", UiHelpers.AccentEmerald, SaveEsp32Settings), CreateRowWeightParams(3, 3));
        espCfgBtns.AddView(CreateActionPillButton("🔒 HMAC Estricto", UiHelpers.AccentDanger, EnableStrictHmacOnEsp32), CreateRowWeightParams(3, 0));
        cardEspCfg.AddView(espCfgBtns);
        col.AddView(cardEspCfg, MarginBottom(12));

        // 1. Identidad RF + Estudio
        LinearLayout cardId = CreateSectionCard("IDENTIDAD RF DEL VEHÍCULO (5 BYTES HEX)", UiHelpers.AccentCyan);
        cardId.AddView(CreateLabelText("Código asignado en CarAlarm.apk (defecto Tacoma '97: 677C897F03):"));

        _identityEdit = CreateStyledEditText("677C897F03", InputTypes.TextFlagCapCharacters | InputTypes.TextFlagNoSuggestions, 12);
        _identityEdit.TextChanged += (_, _) => UpdateFramePreview();
        cardId.AddView(_identityEdit);

        var idBtnRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        idBtnRow.SetPadding(0, dp8, 0, dp8);
        idBtnRow.AddView(CreateActionPillButton("Guardar ID", UiHelpers.AccentEmerald, SaveIdentity), CreateRowWeightParams(0, 3));
        idBtnRow.AddView(CreateActionPillButton("Nuevo ID", UiHelpers.AccentAmber, GenerateNewIdentityInEditor), CreateRowWeightParams(3, 3));
        idBtnRow.AddView(CreateActionPillButton("Copiar ID", UiHelpers.AccentCyan, CopyIdentity), CreateRowWeightParams(3, 0));
        cardId.AddView(idBtnRow);

        _framePreviewText = UiHelpers.CreateText(this, string.Empty, 11f, UiHelpers.TextSecondary, UiHelpers.FontMono);
        _framePreviewText.SetPadding(UiHelpers.Dp(this, 10), dp8, UiHelpers.Dp(this, 10), dp8);
        _framePreviewText.Background = UiHelpers.CreateRoundedCard(Color.Argb(200, 11, 17, 33), UiHelpers.CardBorder, 10f, this);
        cardId.AddView(_framePreviewText);

        _studyBtn = UiHelpers.CreateText(this, "MANTÉN PRESIONADO: MODO ESTUDIO (0x17)", 12.5f, Color.Rgb(254, 202, 202), UiHelpers.FontBold);
        _studyBtn.Gravity = GravityFlags.Center;
        _studyBtn.SetPadding(dp12, dp14, dp12, dp14);
        _studyBtn.Background = UiHelpers.CreateRoundedCard(Color.Argb(180, 69, 20, 26), UiHelpers.AccentDanger, 14f, this);
        _studyBtn.Touch += HandleStudyTouch;
        var studyLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        studyLp.SetMargins(0, dp12, 0, 0);
        cardId.AddView(_studyBtn, studyLp);
        col.AddView(cardId, MarginBottom(12));

        // 2. Servicios Automáticos y Experiencia
        LinearLayout cardExp = CreateSectionCard("AUTOMATIZACIÓN Y EXPERIENCIA", UiHelpers.AccentCyan);
        (_shakeSwitch, _) = CreateSwitchRow(
            cardExp,
            "Agitar para Bloquear/Desbloquear (0xD0)",
            "Servicio en segundo plano con notificación silenciosa. Mutuamente excluyente con Autoinducción.");
        _shakeSwitch.CheckedChange += HandleShakeSwitchChanged;

        cardExp.AddView(CreateLabelText("Sensibilidad de agitado:"));
        var sensRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        sensRow.SetPadding(0, UiHelpers.Dp(this, 4), 0, dp12);
        string[] sensLabels = { "Ligero (20)", "Medio (25)", "Fuerte (30)" };
        for (int i = 0; i < 3; i++)
        {
            int idx = i;
            TextView btn = CreatePillToggleButton(sensLabels[i], () =>
            {
                _prefs.ShakeSensitivity = idx;
                RefreshSensitivityButtons();
                ShakeMonitorService.SyncServiceState(this);
            });
            _sensitivityButtons[i] = btn;
            sensRow.AddView(btn, CreateRowWeightParams(i == 0 ? 0 : 4, i == 2 ? 0 : 4));
        }
        cardExp.AddView(sensRow);

        (_autoSwitchTab3, _) = CreateSwitchRow(
            cardExp,
            "Autoinducción BLE opcional (0xE0)",
            "Emite pulso periódico de 500 ms en segundo plano (sin RSSI). Desactiva Agitar al encenderse.");
        _autoSwitchTab3.CheckedChange += HandleAutoInductionSwitchChanged;

        cardExp.AddView(CreateLabelText("Intervalo Autoinducción:"));
        var autoRow3 = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        autoRow3.SetPadding(0, UiHelpers.Dp(this, 4), 0, dp12);
        for (int i = 0; i < AutoIntervalOptionsSec.Length; i++)
        {
            int sec = AutoIntervalOptionsSec[i];
            TextView btn = CreatePillToggleButton($"{sec} s", () => SetAutoIntervalSec(sec));
            _autoIntervalButtonsTab3[i] = btn;
            autoRow3.AddView(btn, CreateRowWeightParams(i == 0 ? 0 : 3, i == AutoIntervalOptionsSec.Length - 1 ? 0 : 3));
        }
        cardExp.AddView(autoRow3);

        (_hapticsSwitch, _) = CreateSwitchRow(cardExp, "Vibración háptica", "Pulso táctil distinto según bloqueo, apertura o retención.");
        _hapticsSwitch.CheckedChange += (_, e) => { if (!_suppressSwitchEvents) _prefs.HapticsEnabled = e.IsChecked; };

        (_soundsSwitch, _) = CreateSwitchRow(cardExp, "Sonidos de confirmación", "Tonos automotrices cortos en el teléfono.");
        _soundsSwitch.CheckedChange += (_, e) => { if (!_suppressSwitchEvents) _prefs.SoundsEnabled = e.IsChecked; };

        (_tailboxSwitch, _) = CreateSwitchRow(cardExp, "Mostrar botón Canal 2 (0x30) en Inicio", "Muestra el acceso rápido en el Panel Tacoma.");
        _tailboxSwitch.CheckedChange += (_, e) =>
        {
            if (_suppressSwitchEvents) return;
            _prefs.ShowTailboxButton = e.IsChecked;
            RefreshAllUi();
        };
        col.AddView(cardExp, MarginBottom(12));

        // 2B. Control Remoto y Placa Grabada
        LinearLayout cardFob = CreateSectionCard("CONTROL REMOTO Y PLACA GRABADA", UiHelpers.AccentCyan);
        (_fobLockedCoverSwitch, _) = CreateSwitchRow(
            cardFob,
            "Iniciar con tapa cerrada (Modo Seguro)",
            "Mantiene los botones ocultos bajo la placa grabada hasta abrir la llave tipo navaja.");
        _fobLockedCoverSwitch.CheckedChange += (_, e) =>
        {
            if (_suppressSwitchEvents) return;
            _prefs.FobStartLockedCover = e.IsChecked;
        };

        cardFob.AddView(CreateLabelText("Función del Botón 3 en el Control Remoto:"));
        var fobBtn3Row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        fobBtn3Row.SetPadding(0, UiHelpers.Dp(this, 4), 0, dp12);
        _fobBtn3OptMute = CreatePillToggleButton("Silencio (0x20)", () =>
        {
            _prefs.FobButton3UseTailbox = false;
            RefreshFobBtn3Selector();
            _keyFobView.SetButton3Mode(false);
        });
        _fobBtn3OptTailbox = CreatePillToggleButton("Canal 2 / Cajuela", () =>
        {
            _prefs.FobButton3UseTailbox = true;
            RefreshFobBtn3Selector();
            _keyFobView.SetButton3Mode(true);
        });
        fobBtn3Row.AddView(_fobBtn3OptMute, CreateRowWeightParams(0, 4));
        fobBtn3Row.AddView(_fobBtn3OptTailbox, CreateRowWeightParams(4, 0));
        cardFob.AddView(fobBtn3Row);

        cardFob.AddView(CreateLabelText("Datos grabados a láser en la tapa del control:"));
        _plateVehicleEdit = CreateTextRow(cardFob, "Vehículo:", AlarmPreferences.DefaultPlateVehicle, 26);
        _plateYearEdit = CreateTextRow(cardFob, "Año:", AlarmPreferences.DefaultPlateYear, 8);
        _plateNumberEdit = CreateTextRow(cardFob, "Placa:", AlarmPreferences.DefaultPlateNumber, 16);
        _plateColorEdit = CreateTextRow(cardFob, "Color:", AlarmPreferences.DefaultPlateColor, 16);
        _plateVinEdit = CreateTextRow(cardFob, "VIN:", AlarmPreferences.DefaultPlateVin, 20);
        _plateOwnerEdit = CreateTextRow(cardFob, "Dueño:", AlarmPreferences.DefaultPlateOwner, 28);

        var plateSaveBtn = CreateActionPillButton("Guardar placa del control", UiHelpers.AccentCyan, SavePlateInfo);
        var plateSaveLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = dp8,
        };
        cardFob.AddView(plateSaveBtn, plateSaveLp);
        col.AddView(cardFob, MarginBottom(12));

        // 3. Códigos RF y Temporización
        LinearLayout cardRf = CreateSectionCard("CÓDIGOS RF Y TEMPORIZACIÓN (AVANZADO)", UiHelpers.AccentAmber);
        cardRf.AddView(CreateLabelText("Duración pulso simple (50 a 1000 ms, defecto 300 ms):"));
        _durationEdit = CreateStyledEditText("300", InputTypes.ClassNumber, 4);
        cardRf.AddView(_durationEdit);

        cardRf.AddView(CreateLabelText("Pausa entre pasos de macro (200 a 2000 ms, defecto 900 ms):"));
        _pauseEdit = CreateStyledEditText("900", InputTypes.ClassNumber, 4);
        cardRf.AddView(_pauseEdit);

        _codeLockEdit = CreateCodeRow(cardRf, "Bloqueo (B1 Lock):", "0x80");
        _codeUnlockEdit = CreateCodeRow(cardRf, "Desbloqueo (B2 Unlock):", "0x40");
        _codeMuteEdit = CreateCodeRow(cardRf, "Silencio (B3 Mute):", "0x20");
        _codeFindEdit = CreateCodeRow(cardRf, "Pánico / Buscar:", "0x10");
        _codeTailboxEdit = CreateCodeRow(cardRf, "Canal 2 / Cajuela (B4):", "0x30");
        _codeStudyEdit = CreateCodeRow(cardRf, "Modo Estudio:", "0x17");
        _codeFreqEdit = CreateCodeRow(cardRf, "Código Frecuencia:", "0x14");
        _codeShakeEdit = CreateCodeRow(cardRf, "Agitar (Shake):", "0xD0");
        _codeAutoEdit = CreateCodeRow(cardRf, "Autoinducción (Auto):", "0xE0");

        var rfBtnRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        rfBtnRow.SetPadding(0, dp12, 0, dp8);
        rfBtnRow.AddView(CreateActionPillButton("Guardar códigos", UiHelpers.AccentEmerald, SaveRfSettings), CreateRowWeightParams(0, 4));
        rfBtnRow.AddView(CreateActionPillButton("Enviar Freq (0x14)", UiHelpers.AccentCyan, () =>
        {
            FeedbackHelper.Play(this, FeedbackPattern.HoldTick);
            BleTransmitter.Instance.SendBurst(this, _prefs.FreqCode);
        }), CreateRowWeightParams(4, 0));
        cardRf.AddView(rfBtnRow);

        cardRf.AddView(CreateActionPillButton("Restaurar valores de fábrica", UiHelpers.AccentAmber, () =>
        {
            _prefs.ResetFactoryCodes();
            LoadSettingsValues();
            RefreshAllUi();
            Toast.MakeText(this, "Códigos restaurados a valores de fábrica", ToastLength.Short)?.Show();
        }));
        col.AddView(cardRf, MarginBottom(12));

        // 4. Info App
        LinearLayout cardAbout = CreateSectionCard("SISTEMA Y SEGURIDAD", UiHelpers.AccentEmerald);
        cardAbout.AddView(CreateBodyText(
            "Tacoma '97 · v1.4.4 (build 14)\n"
            + "Identidad y códigos locales · Zero Internet · Zero Ubicación GPS.\n"
            + "Fase 1: Canal BLE 37 (0xFFF0) · Fase 2: Co-Piloto ESP32 BLE GATT + HMAC-256 + RSSI."));
        col.AddView(cardAbout);

        return col;
    }

    // -------------------------------------------------------------------------
    // TRANSMISIÓN BLE Y ACCIONES
    // -------------------------------------------------------------------------
    private bool EnsureBleReady()
    {
        if (!BleTransmitter.HasAdvertisePermission(this))
        {
            _liveStatusMessage = "Falta permiso Bluetooth Advertise";
            RefreshFooter();
            RequestBlePermissionsIfNeeded();
            return false;
        }

        if (!BleTransmitter.IsBluetoothEnabled(this))
        {
            _liveStatusMessage = "Enciende Bluetooth para enviar comandos";
            RefreshFooter();
            PromptEnableBluetooth();
            return false;
        }

        return true;
    }

    private void SendSingleCommand(byte cmdCode, string label, FeedbackPattern pattern, int lightFlashes)
    {
        if (!EnsureBleReady())
        {
            return;
        }

        FeedbackHelper.Play(this, pattern);
        _heroView.TriggerLightFlash(lightFlashes, lightFlashes >= 4 ? 110 : 155);
        _liveStatusMessage = $"Transmitiendo {label} (0x{cmdCode:X2})...";
        RefreshFooter();

        BleTransmitter.Instance.SendBurst(this, cmdCode, onFinished: () =>
        {
            RunOnUiThread(() =>
            {
                _prefs.RecordSentCommand(cmdCode);
                _liveStatusMessage = $"{label} enviado (0x{cmdCode:X2})";
                TacomaWidgetProvider.RequestUpdate(this);
                TacomaQuickTileService.RequestRefresh(this);
                RefreshAllUi();
            });
        });
    }

    private void SendSingleBurstWithDuration(
        byte cmdCode,
        int durationMs,
        string label,
        string targetState,
        bool updateState,
        FeedbackPattern pattern,
        int lightFlashes)
    {
        if (!EnsureBleReady())
        {
            return;
        }

        FeedbackHelper.Play(this, pattern);
        _heroView.TriggerLightFlash(lightFlashes, lightFlashes >= 4 ? 110 : 155);
        _liveStatusMessage = $"Transmitiendo {label} (0x{cmdCode:X2})...";
        RefreshFooter();

        BleTransmitter.Instance.SendBurst(this, cmdCode, durationMs, onFinished: () =>
        {
            RunOnUiThread(() =>
            {
                string nextState = updateState ? targetState : _prefs.LastCommandState;
                _prefs.RecordSentMacro(nextState, label);
                _liveStatusMessage = $"{label} completado (0x{cmdCode:X2})";
                TacomaWidgetProvider.RequestUpdate(this);
                TacomaQuickTileService.RequestRefresh(this);
                RefreshAllUi();
            });
        });
    }

    private void SendMacroSequence(
        string targetState,
        string description,
        CommandStep[] steps,
        FeedbackPattern pattern,
        int lightFlashes)
    {
        if (!EnsureBleReady())
        {
            return;
        }

        FeedbackHelper.Play(this, pattern);
        _liveStatusMessage = $"Iniciando {description}...";
        RefreshFooter();

        BleTransmitter.Instance.SendSequence(
            this,
            steps,
            onStepStarted: (index, code) =>
            {
                RunOnUiThread(() =>
                {
                    _liveStatusMessage = $"Paso {index + 1}/{steps.Length}: 0x{code:X2}...";
                    RefreshFooter();
                });
            },
            onFinished: () =>
            {
                RunOnUiThread(() =>
                {
                    _prefs.RecordSentMacro(targetState, description);
                    _heroView.TriggerLightFlash(lightFlashes, 145);
                    _liveStatusMessage = $"{description} enviado";
                    TacomaWidgetProvider.RequestUpdate(this);
                    TacomaQuickTileService.RequestRefresh(this);
                    RefreshAllUi();
                });
            });
    }

    private byte ActiveBtn3Code => _prefs.ActiveBtn3Code;

    private void RefreshBtn3Selector()
    {
        bool useFind = _prefs.Btn3UseFindCode;
        StyleTogglePill(_btn3OptMute, !useFind, UiHelpers.AccentCyan);
        StyleTogglePill(_btn3OptFind, useFind, UiHelpers.AccentCyan);
        byte code = ActiveBtn3Code;
        string name = useFind ? "Find/Pánico" : "Mute/Silencio";
        _btn3SummaryText.Text = $"Secuencias usarán 0x{code:X2} ({name}) como Botón 3 (*)";
    }

    // -------------------------------------------------------------------------
    // HANDLERS DE SERVICIOS Y AJUSTES
    // -------------------------------------------------------------------------
    private void HandleStudyTouch(object? sender, View.TouchEventArgs e)
    {
        switch (e.Event?.ActionMasked)
        {
            case MotionEventActions.Down:
                _studyBtn.Background = UiHelpers.CreateRoundedCard(Color.Rgb(110, 26, 32), Color.Rgb(252, 165, 165), 14f, this, 1.8f);
                _studyBtn.Text = $"TRANSMITIENDO ESTUDIO (0x{_prefs.StudyCode:X2})...";
                FeedbackHelper.TriggerHaptic(this, FeedbackPattern.HoldTick);
                BleTransmitter.Instance.StartContinuous(this, _prefs.StudyCode);
                e.Handled = true;
                break;

            case MotionEventActions.Up:
            case MotionEventActions.Cancel:
                _studyBtn.Background = UiHelpers.CreateRoundedCard(Color.Argb(180, 69, 20, 26), UiHelpers.AccentDanger, 14f, this);
                _studyBtn.Text = $"MANTÉN PRESIONADO: MODO ESTUDIO (0x{_prefs.StudyCode:X2})";
                BleTransmitter.Instance.StopContinuous(this, _prefs.StudyCode);
                e.Handled = true;
                break;
        }
    }

    private void HandleShakeSwitchChanged(object? sender, CompoundButton.CheckedChangeEventArgs e)
    {
        if (_suppressSwitchEvents)
        {
            return;
        }

        if (e.IsChecked)
        {
            if (!BleTransmitter.HasAdvertisePermission(this))
            {
                SetSwitchCheckedSafely(_shakeSwitch, false);
                RequestBlePermissionsIfNeeded();
                Toast.MakeText(this, "Otorga permiso Bluetooth para activar Agitar", ToastLength.Short)?.Show();
                return;
            }

            RequestNotificationPermissionIfNeeded();

            if (_prefs.AutoInductionEnabled)
            {
                _prefs.AutoInductionEnabled = false;
                AutoInductionService.SyncServiceState(this);
                Toast.MakeText(this, "Autoinducción 0xE0 desactivada (modo exclusivo)", ToastLength.Short)?.Show();
            }
        }

        _prefs.ShakeEnabled = e.IsChecked;
        ShakeMonitorService.SyncServiceState(this);
        RefreshServiceUiControls();
        RefreshFooter();
    }

    private void HandleAutoInductionSwitchChanged(object? sender, CompoundButton.CheckedChangeEventArgs e)
    {
        if (_suppressSwitchEvents)
        {
            return;
        }

        if (e.IsChecked)
        {
            if (!BleTransmitter.HasAdvertisePermission(this))
            {
                SetSwitchCheckedSafely(_autoSwitchTab1, false);
                SetSwitchCheckedSafely(_autoSwitchTab3, false);
                RequestBlePermissionsIfNeeded();
                Toast.MakeText(this, "Otorga permiso Bluetooth para activar Autoinducción", ToastLength.Short)?.Show();
                return;
            }

            RequestNotificationPermissionIfNeeded();

            if (_prefs.ShakeEnabled)
            {
                _prefs.ShakeEnabled = false;
                ShakeMonitorService.SyncServiceState(this);
                Toast.MakeText(this, "Modo Agitar 0xD0 desactivado (modo exclusivo)", ToastLength.Short)?.Show();
            }
        }

        _prefs.AutoInductionEnabled = e.IsChecked;
        AutoInductionService.SyncServiceState(this);
        RefreshServiceUiControls();
        RefreshFooter();
    }

    private void TriggerSmartSilentMacro()
    {
        string state = _prefs.LastCommandState;
        if (state == AlarmStateNames.Armed || state == AlarmStateNames.Muted)
        {
            TriggerSilentDisarmMacro();
        }
        else
        {
            TriggerSilentArmMacro();
        }
    }

    private void TriggerSilentDisarmMacro()
    {
        int dur = _prefs.SendDurationMs;
        int pause = _prefs.MacroStepPauseMs;
        SendMacroSequence(
            AlarmStateNames.Disarmed,
            "Desarmado silencioso (B3→B2)",
            new[]
            {
                new CommandStep(ActiveBtn3Code, dur, pause),
                new CommandStep(_prefs.UnlockCode, dur),
            },
            FeedbackPattern.Unlock,
            lightFlashes: 2);
    }

    private void TriggerSilentArmMacro()
    {
        int dur = _prefs.SendDurationMs;
        int pause = _prefs.MacroStepPauseMs;
        SendMacroSequence(
            AlarmStateNames.Muted,
            "Armado silencioso (B3→B1)",
            new[]
            {
                new CommandStep(ActiveBtn3Code, dur, pause),
                new CommandStep(_prefs.LockCode, dur),
            },
            FeedbackPattern.Mute,
            lightFlashes: 1);
    }

    private void ToggleAutoInductionFromFob()
    {
        bool enable = !_prefs.AutoInductionEnabled;
        if (enable)
        {
            if (!BleTransmitter.HasAdvertisePermission(this))
            {
                RequestBlePermissionsIfNeeded();
                Toast.MakeText(this, "Otorga permiso Bluetooth para activar Autoinducción", ToastLength.Short)?.Show();
                return;
            }

            RequestNotificationPermissionIfNeeded();

            if (_prefs.ShakeEnabled)
            {
                _prefs.ShakeEnabled = false;
                ShakeMonitorService.SyncServiceState(this);
            }
        }

        _prefs.AutoInductionEnabled = enable;
        AutoInductionService.SyncServiceState(this);
        RefreshAllUi();

        string msg = enable
            ? $"Autoinducción BLE (0xE0) activada ({_prefs.AutoInductionIntervalSec} s)"
            : "Autoinducción BLE (0xE0) desactivada";
        Toast.MakeText(this, msg, ToastLength.Short)?.Show();
    }

    private void SetAutoIntervalSec(int sec)
    {
        _prefs.AutoInductionIntervalSec = sec;
        RefreshAutoIntervalButtons();
        if (_prefs.AutoInductionEnabled)
        {
            AutoInductionService.SyncServiceState(this);
        }
    }

    private void LoadSettingsValues()
    {
        _identityEdit.Text = _prefs.PhoneIdentity;
        _esp32MacEdit.Text = _prefs.Esp32Mac;
        _esp32KeyEdit.Text = _prefs.Esp32HmacKeyHex;
        _durationEdit.Text = _prefs.SendDurationMs.ToString();
        _pauseEdit.Text = _prefs.MacroStepPauseMs.ToString();

        _codeLockEdit.Text = AlarmPreferences.FormatByteHex(_prefs.LockCode);
        _codeUnlockEdit.Text = AlarmPreferences.FormatByteHex(_prefs.UnlockCode);
        _codeMuteEdit.Text = AlarmPreferences.FormatByteHex(_prefs.MuteCode);
        _codeFindEdit.Text = AlarmPreferences.FormatByteHex(_prefs.FindCarCode);
        _codeTailboxEdit.Text = AlarmPreferences.FormatByteHex(_prefs.TailboxCode);
        _codeStudyEdit.Text = AlarmPreferences.FormatByteHex(_prefs.StudyCode);
        _codeFreqEdit.Text = AlarmPreferences.FormatByteHex(_prefs.FreqCode);
        _codeShakeEdit.Text = AlarmPreferences.FormatByteHex(_prefs.ShakeCode);
        _codeAutoEdit.Text = AlarmPreferences.FormatByteHex(_prefs.AutoCode);

        _studyBtn.Text = $"MANTÉN PRESIONADO: MODO ESTUDIO (0x{_prefs.StudyCode:X2})";
        _plateVehicleEdit.Text = _prefs.PlateVehicle;
        _plateYearEdit.Text = _prefs.PlateYear;
        _plateNumberEdit.Text = _prefs.PlateNumber;
        _plateColorEdit.Text = _prefs.PlateColor;
        _plateVinEdit.Text = _prefs.PlateVin;
        _plateOwnerEdit.Text = _prefs.PlateOwner;

        RefreshServiceUiControls();
        RefreshVehicleProfilesUi();
        UpdateFramePreview();
    }

    private void RefreshServiceUiControls()
    {
        SetSwitchCheckedSafely(_shakeSwitch, _prefs.ShakeEnabled);
        SetSwitchCheckedSafely(_autoSwitchTab1, _prefs.AutoInductionEnabled);
        SetSwitchCheckedSafely(_autoSwitchTab3, _prefs.AutoInductionEnabled);
        SetSwitchCheckedSafely(_hapticsSwitch, _prefs.HapticsEnabled);
        SetSwitchCheckedSafely(_soundsSwitch, _prefs.SoundsEnabled);
        SetSwitchCheckedSafely(_tailboxSwitch, _prefs.ShowTailboxButton);
        SetSwitchCheckedSafely(_fobLockedCoverSwitch, _prefs.FobStartLockedCover);
        _keyFobView.SetAutoInductionEnabled(_prefs.AutoInductionEnabled);

        RefreshSensitivityButtons();
        RefreshAutoIntervalButtons();
        RefreshBtn3Selector();
        RefreshFobBtn3Selector();
        RefreshEsp32Ui();
    }

    private void SetSwitchCheckedSafely(Switch sw, bool value)
    {
        _suppressSwitchEvents = true;
        sw.Checked = value;
        _suppressSwitchEvents = false;
    }

    private void RefreshSensitivityButtons()
    {
        int current = _prefs.ShakeSensitivity;
        for (int i = 0; i < _sensitivityButtons.Length; i++)
        {
            StyleTogglePill(_sensitivityButtons[i], i == current, UiHelpers.AccentCyan);
        }
    }

    private void RefreshAutoIntervalButtons()
    {
        int sec = _prefs.AutoInductionIntervalSec;
        for (int i = 0; i < AutoIntervalOptionsSec.Length; i++)
        {
            bool active = AutoIntervalOptionsSec[i] == sec;
            StyleTogglePill(_autoIntervalButtonsTab1[i], active, UiHelpers.AccentViolet);
            StyleTogglePill(_autoIntervalButtonsTab3[i], active, UiHelpers.AccentViolet);
        }
    }

    private void SaveIdentity()
    {
        if (!BleProtocolEncoder.TryParseIdentityHex(_identityEdit.Text, out byte[] parsed))
        {
            Toast.MakeText(this, "La identidad debe tener exactamente 10 caracteres hex", ToastLength.Short)?.Show();
            return;
        }

        string formatted = BleProtocolEncoder.FormatHex(parsed);
        _prefs.PhoneIdentity = formatted;
        _prefs.SaveActiveProfileFromCurrentPrefs();
        _identityEdit.Text = formatted;
        UpdateFramePreview();
        RefreshVehicleProfilesUi();
        RefreshFooter();
        Toast.MakeText(this, $"Identidad guardada: {formatted}", ToastLength.Short)?.Show();
    }

    private void GenerateNewIdentityInEditor()
    {
        string generated = AlarmPreferences.GenerateRandomIdentityHex();
        _identityEdit.Text = generated;
        UpdateFramePreview();
        Toast.MakeText(this, $"ID generado: {generated} — Pulsa Guardar ID para aplicarlo", ToastLength.Short)?.Show();
    }

    private void CopyIdentity()
    {
        var clipboard = GetSystemService(ClipboardService) as Android.Content.ClipboardManager;
        if (clipboard is not null)
        {
            clipboard.PrimaryClip = ClipData.NewPlainText("TacomaID", _prefs.PhoneIdentity);
            Toast.MakeText(this, $"Copiado: {_prefs.PhoneIdentity}", ToastLength.Short)?.Show();
        }
    }

    private void SaveRfSettings()
    {
        if (!int.TryParse(_durationEdit.Text, out int dur) || dur < 50 || dur > 1000)
        {
            Toast.MakeText(this, "Duración simple debe ser entre 50 y 1000 ms", ToastLength.Short)?.Show();
            return;
        }

        if (!int.TryParse(_pauseEdit.Text, out int pause) || pause < 200 || pause > 2000)
        {
            Toast.MakeText(this, "Pausa de macros debe ser entre 200 y 2000 ms", ToastLength.Short)?.Show();
            return;
        }

        if (!BleProtocolEncoder.TryParseCommandByte(_codeLockEdit.Text, out byte cLock) ||
            !BleProtocolEncoder.TryParseCommandByte(_codeUnlockEdit.Text, out byte cUnlock) ||
            !BleProtocolEncoder.TryParseCommandByte(_codeMuteEdit.Text, out byte cMute) ||
            !BleProtocolEncoder.TryParseCommandByte(_codeFindEdit.Text, out byte cFind) ||
            !BleProtocolEncoder.TryParseCommandByte(_codeTailboxEdit.Text, out byte cTailbox) ||
            !BleProtocolEncoder.TryParseCommandByte(_codeStudyEdit.Text, out byte cStudy) ||
            !BleProtocolEncoder.TryParseCommandByte(_codeFreqEdit.Text, out byte cFreq) ||
            !BleProtocolEncoder.TryParseCommandByte(_codeShakeEdit.Text, out byte cShake) ||
            !BleProtocolEncoder.TryParseCommandByte(_codeAutoEdit.Text, out byte cAuto))
        {
            Toast.MakeText(this, "Revisa los códigos hex (formato válido: 0x80)", ToastLength.Short)?.Show();
            return;
        }

        _prefs.SendDurationMs = dur;
        _prefs.MacroStepPauseMs = pause;
        _prefs.LockCode = cLock;
        _prefs.UnlockCode = cUnlock;
        _prefs.MuteCode = cMute;
        _prefs.FindCarCode = cFind;
        _prefs.TailboxCode = cTailbox;
        _prefs.StudyCode = cStudy;
        _prefs.FreqCode = cFreq;
        _prefs.ShakeCode = cShake;
        _prefs.AutoCode = cAuto;

        LoadSettingsValues();
        RefreshAllUi();
        if (_prefs.AutoInductionEnabled)
        {
            AutoInductionService.SyncServiceState(this);
        }
        Toast.MakeText(this, "Configuración RF guardada", ToastLength.Short)?.Show();
    }

    private void UpdateFramePreview()
    {
        if (BleProtocolEncoder.TryParseIdentityHex(_identityEdit.Text, out byte[] id))
        {
            byte[] payload = BleProtocolEncoder.BuildCommandPayload(id, _prefs.LockCode);
            _framePreviewText.Text = $"0xFFF0 Lock (0x{_prefs.LockCode:X2}): {BleProtocolEncoder.FormatHex(payload)}";
        }
        else
        {
            _framePreviewText.Text = "Ingresa 10 dígitos hex válidos (0-9, A-F) para vista previa RF";
        }
    }

    // -------------------------------------------------------------------------
    // EVENTOS BLE Y ACTUALIZACIÓN UI
    // -------------------------------------------------------------------------
    private void HandleTxStateChanged(bool isTransmitting, byte cmdCode)
    {
        RunOnUiThread(() =>
        {
            _heroView.SetTransmitting(isTransmitting);
            _keyFobView.SetTransmitting(isTransmitting);
        });
    }

    private void HandleTxError(string error)
    {
        RunOnUiThread(() =>
        {
            _liveStatusMessage = error;
            RefreshFooter();
            Toast.MakeText(this, error, ToastLength.Short)?.Show();
        });
    }

    private void HandleBurstCompleted(byte cmdCode)
    {
        RunOnUiThread(() =>
        {
            _heroView.SetTransmitting(false);
            _keyFobView.SetTransmitting(false);
        });
    }

    private void HandleBtPillClick()
    {
        if (!BleTransmitter.HasAdvertisePermission(this))
        {
            RequestBlePermissionsIfNeeded();
        }
        else if (!BleTransmitter.IsBluetoothEnabled(this))
        {
            PromptEnableBluetooth();
        }
        else
        {
            Toast.MakeText(this, "Bluetooth LE listo para emitir a la Tacoma '97", ToastLength.Short)?.Show();
        }
    }

    private void ToggleEsp32Connection()
    {
        if (_prefs.Esp32AutoConnect
            || Esp32GattClient.Instance.State == Esp32ConnectionState.Connected
            || Esp32GattClient.Instance.State == Esp32ConnectionState.Connecting
            || Esp32GattClient.Instance.State == Esp32ConnectionState.Scanning)
        {
            _prefs.Esp32AutoConnect = false;
            Esp32KeepAliveService.SyncServiceState(this);
            Esp32GattClient.Instance.Disconnect();
            RefreshEsp32Ui();
            return;
        }

        if (!BleTransmitter.HasConnectPermission(this))
        {
            RequestBlePermissionsIfNeeded();
            Toast.MakeText(this, "Otorga permisos Bluetooth para conectar a la ESP32", ToastLength.Short)?.Show();
            return;
        }

        if (!BleTransmitter.IsBluetoothEnabled(this))
        {
            PromptEnableBluetooth();
            return;
        }

        _prefs.Esp32AutoConnect = true;
        Esp32GattClient.Instance.Connect(this, _prefs.Esp32Mac);
        Esp32KeepAliveService.SyncServiceState(this);
    }

    private void SendEsp32Action(Esp32Command cmd, string label, byte param = 0)
    {
        if (Esp32GattClient.Instance.State != Esp32ConnectionState.Connected)
        {
            Toast.MakeText(this, "Conecta primero a la ESP32 en esta tarjeta", ToastLength.Short)?.Show();
            return;
        }

        bool ok = Esp32GattClient.Instance.SendCommand(_prefs, cmd, param);
        if (ok)
        {
            FeedbackHelper.Play(this, FeedbackPattern.Lock);
            Toast.MakeText(this, $"ESP32: {label}", ToastLength.Short)?.Show();
        }
        else
        {
            Toast.MakeText(this, "No se pudo enviar comando a la ESP32", ToastLength.Short)?.Show();
        }
    }

    private void PasteEsp32KeyFromClipboard()
    {
        var clip = GetSystemService(ClipboardService) as Android.Content.ClipboardManager;
        string? raw = clip?.PrimaryClip?.GetItemAt(0)?.CoerceToText(this)?.Trim();
        if (string.IsNullOrWhiteSpace(raw))
        {
            Toast.MakeText(this, "Portapapeles vacío", ToastLength.Short)?.Show();
            return;
        }
        // Permite pegar directamente "[SEC] KEY_HEX=..." o la linea de secrets.h
        string clean = raw.Replace("[SEC] KEY_HEX=", "", StringComparison.OrdinalIgnoreCase)
                          .Replace("#define TACOMA_HMAC_KEY_HEX", "", StringComparison.OrdinalIgnoreCase)
                          .Replace("\"", "")
                          .Trim()
                          .ToUpperInvariant();
        _esp32KeyEdit.Text = clean;
        Toast.MakeText(this, clean.Length == 64 ? "Llave 64 hex pegada. Pulsa 'Guardar ESP32'." : $"Texto pegado ({clean.Length} chars)", ToastLength.Short)?.Show();
    }

    private void EnableStrictHmacOnEsp32()
    {
        if (!Esp32Protocol.TryParseHexKey(_prefs.Esp32HmacKeyHex, out _))
        {
            Toast.MakeText(this, "Primero pega y guarda tu llave HMAC-256 (64 hex)", ToastLength.Long)?.Show();
            return;
        }
        if (Esp32GattClient.Instance.State != Esp32ConnectionState.Connected)
        {
            Toast.MakeText(this, "Conecta primero a la ESP32 en la pestaña Co-Piloto", ToastLength.Short)?.Show();
            return;
        }
        SendEsp32Action(Esp32Command.SetStrictAuth, "Modo Estricto HMAC-256 ACTIVADO en ESP32", 1);
    }

    private void RefreshEsp32ProximityUi()
    {
        if (_esp32ProximitySwitch is null) return;
        SetSwitchCheckedSafely(_esp32ProximitySwitch, _prefs.Esp32ProximityEnabled);
        int active = _prefs.Esp32ProximityPreset;
        for (int i = 0; i < _esp32ProxPresetBtns.Length; i++)
        {
            StyleTogglePill(_esp32ProxPresetBtns[i], i == active, UiHelpers.AccentEmerald);
        }

        var (u, l) = _prefs.GetEsp32ProximityThresholds();
        var client = Esp32GattClient.Instance;
        if (!_prefs.Esp32ProximityEnabled)
        {
            _esp32ProxStatusText.Text = "Proximidad RSSI: OFF (control 100% manual)";
        }
        else if (client.State != Esp32ConnectionState.Connected)
        {
            _esp32ProxStatusText.Text = $"Proximidad RSSI: ON ({u}/{l} dBm) · Esperando conexión ESP32";
        }
        else if (client.LastTelemetry is Esp32Telemetry t && t.IgnitionOn)
        {
            _esp32ProxStatusText.Text = $"Proximidad RSSI: BLOQUEADA (Ignición ON · {t.Rssi} dBm)";
        }
        else if (client.LastTelemetry is Esp32Telemetry t2)
        {
            _esp32ProxStatusText.Text = $"Proximidad RSSI: ACTIVA ({u}/{l} dBm) · Actual: {t2.Rssi} dBm";
        }
    }

    private void SaveEsp32Settings()
    {
        string mac = (_esp32MacEdit.Text ?? string.Empty).Trim().ToUpperInvariant();
        string key = (_esp32KeyEdit.Text ?? string.Empty).Trim().ToUpperInvariant();

        if (!string.IsNullOrEmpty(key) && !Esp32Protocol.TryParseHexKey(key, out _))
        {
            Toast.MakeText(this, "La llave HMAC debe estar vacía o tener 64 caracteres hex", ToastLength.Long)?.Show();
            return;
        }

        _prefs.Esp32Mac = string.IsNullOrEmpty(mac) ? Esp32Protocol.DefaultEsp32Mac : mac;
        _prefs.Esp32HmacKeyHex = key;
        HideSoftKeyboard();
        Toast.MakeText(this, string.IsNullOrEmpty(key) ? "ESP32 guardada (modo banco)" : "ESP32 guardada con firma HMAC-256", ToastLength.Short)?.Show();
    }

    private void HandleEsp32StateChanged(Esp32ConnectionState state, string statusText)
    {
        RefreshEsp32Ui();
    }

    private void HandleEsp32Telemetry(Esp32Telemetry telemetry)
    {
        RefreshEsp32Ui();
    }

    private void HandleEsp32EventLog(string line)
    {
        if (_esp32LogBuffer.Count >= 8) _esp32LogBuffer.RemoveAt(0);
        _esp32LogBuffer.Add(line);
        _esp32EventText.Text = string.Join("\n", _esp32LogBuffer);
    }

    private void RefreshEsp32Ui()
    {
        if (_esp32StatusText is null) return;

        var client = Esp32GattClient.Instance;
        _esp32StatusText.Text = client.StatusText;
        _esp32StatusText.SetTextColor(client.State == Esp32ConnectionState.Connected
            ? UiHelpers.AccentEmerald
            : client.State == Esp32ConnectionState.Disconnected ? UiHelpers.TextSecondary : UiHelpers.AccentAmber);

        bool isDisconnected = client.State == Esp32ConnectionState.Disconnected && !_prefs.Esp32AutoConnect;
        _esp32ConnectBtn.Text = isDisconnected ? "Conectar" : "Desconectar";
        Color btnAccent = isDisconnected ? UiHelpers.AccentEmerald : UiHelpers.AccentDanger;
        _esp32ConnectBtn.SetTextColor(btnAccent);
        _esp32ConnectBtn.Background = UiHelpers.CreateRoundedCard(
            Color.Argb(180, btnAccent.R / 5, btnAccent.G / 5, btnAccent.B / 5),
            btnAccent,
            12f,
            this);

        if (client.LastTelemetry is Esp32Telemetry t && client.State == Esp32ConnectionState.Connected)
        {
            string bat = t.HasVehiclePower ? $"{t.BatteryVolts:F2}V" : "USB";
            string temp = t.HasTemperature ? $" · {t.TemperatureC:F1}°C" : "";
            string nova = t.NovaConfigured ? " · NovaDomos OK" : "";
            string ota = t.OtaActive ? " · OTA ON" : "";
            _esp32TelemetryText.Text =
                $"Bat: {bat} · RSSI: {t.Rssi} dBm{temp}{nova}{ota}\n" +
                $"Ign: {(t.IgnitionOn ? "ON" : "OFF")} · Ptas: {(t.DoorOpen ? "ABIERTA" : "OK")} · Cofre: {(t.HoodOpen ? "ABIERTO" : "OK")} · Arm: {(t.Armed ? "SÍ" : "NO")}";
            SetSwitchCheckedSafely(_esp32AutoArriveSwitch, t.AutoArriveOn);
        }
        else if (client.State == Esp32ConnectionState.Disconnected)
        {
            _esp32TelemetryText.Text = "Conecta a TacomaAlarm-ESP32 para ver batería, puertas, cofre, ignición, temperatura y RSSI en vivo.";
        }

        if (_esp32LogBuffer.Count == 0)
        {
            _esp32EventText.Text = $"Último evento: {client.LastEventLine}";
        }
        RefreshEsp32ProximityUi();
    }

    private void RequestBlePermissionsIfNeeded()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(31))
        {
            return;
        }

        var missing = new List<string>();
        if (CheckSelfPermission(Manifest.Permission.BluetoothAdvertise) != Permission.Granted)
        {
            missing.Add(Manifest.Permission.BluetoothAdvertise);
        }
        if (CheckSelfPermission(Manifest.Permission.BluetoothConnect) != Permission.Granted)
        {
            missing.Add(Manifest.Permission.BluetoothConnect);
        }
        if (CheckSelfPermission(Manifest.Permission.BluetoothScan) != Permission.Granted)
        {
            missing.Add(Manifest.Permission.BluetoothScan);
        }

        if (missing.Count > 0)
        {
            RequestPermissions(missing.ToArray(), ReqBlePermissions);
        }
    }

    private void RequestNotificationPermissionIfNeeded()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33)
            && CheckSelfPermission(Manifest.Permission.PostNotifications) != Permission.Granted)
        {
            RequestPermissions(new[] { Manifest.Permission.PostNotifications }, ReqPostNotifications);
        }
    }

    private void PromptEnableBluetooth()
    {
        if (!BleTransmitter.HasConnectPermission(this))
        {
            RequestBlePermissionsIfNeeded();
            return;
        }

        try
        {
            var intent = new Intent(BluetoothAdapter.ActionRequestEnable);
#pragma warning disable CA1422
            StartActivityForResult(intent, ReqEnableBluetooth);
#pragma warning restore CA1422
        }
        catch
        {
            Toast.MakeText(this, "Activa Bluetooth desde los ajustes del teléfono", ToastLength.Short)?.Show();
        }
    }

    private void RefreshAllUi()
    {
        if (!BleTransmitter.HasAdvertisePermission(this))
        {
            _keyFobView.SetBleState(BleIndicatorState.PermissionMissing);
        }
        else if (!BleTransmitter.IsBluetoothEnabled(this))
        {
            _keyFobView.SetBleState(BleIndicatorState.BluetoothOff);
        }
        else
        {
            _keyFobView.SetBleState(BleIndicatorState.Ready);
        }

        string state = _prefs.LastCommandState;
        _heroView.SetAlarmState(state);
        _keyFobView.SetAlarmState(state);
        _keyFobView.SetAutoInductionEnabled(_prefs.AutoInductionEnabled);
        _keyFobView.SetButton3Mode(_prefs.FobButton3UseTailbox);
        _keyFobView.SetPlateInfo(_prefs.PlateVehicle, _prefs.PlateYear, _prefs.PlateNumber, _prefs.PlateColor, _prefs.PlateVin, _prefs.PlateOwner);
        RefreshHeaderVehicleTitle();
        RefreshControlMode();

        (string badgeText, Color badgeFg, Color badgeBg, Color badgeStroke) = state switch
        {
            AlarmStateNames.Armed => ("ARMADA · CORTE DE MOTOR ACTIVO", Color.Rgb(252, 165, 165), Color.Argb(180, 46, 20, 25), UiHelpers.AccentDanger),
            AlarmStateNames.Disarmed => ("DESARMADA · ACCESO LIBRE", Color.Rgb(110, 231, 183), Color.Argb(180, 16, 41, 34), UiHelpers.AccentEmerald),
            AlarmStateNames.Muted => ("ARMADA EN SILENCIO", Color.Rgb(252, 211, 77), Color.Argb(180, 41, 33, 19), UiHelpers.AccentAmber),
            AlarmStateNames.Find => ("ALERTA / BÚSQUEDA ACTIVADA", Color.Rgb(253, 224, 71), Color.Argb(180, 48, 34, 14), Color.Rgb(255, 170, 0)),
            AlarmStateNames.Valet => ("MODO VALET ACTIVO · LED FIJO", Color.Rgb(221, 214, 254), Color.Argb(180, 40, 24, 68), UiHelpers.AccentViolet),
            _ => ("LISTA · SIN COMANDO RECIENTE", Color.Rgb(125, 211, 252), Color.Argb(180, 17, 30, 46), UiHelpers.AccentCyan),
        };

        _stateBadge.Text = badgeText;
        _stateBadge.SetTextColor(badgeFg);
        _stateBadge.Background = UiHelpers.CreateRoundedCard(badgeBg, badgeStroke, 16f, this);

        long ts = _prefs.LastCommandTimestampMs;
        if (ts > 0)
        {
            string localTime = DateTimeOffset.FromUnixTimeMilliseconds(ts).ToLocalTime().ToString("HH:mm:ss");
            _telemetrySub.Text = $"{_prefs.LastActionDescription} · {localTime} · Enlace unidireccional";
        }
        else
        {
            _telemetrySub.Text = "Enlace RF unidireccional · Canal 37 · 0xFFF0";
        }

        _btnLock.SetActiveHighlight(state == AlarmStateNames.Armed);
        _btnUnlock.SetActiveHighlight(state == AlarmStateNames.Disarmed);
        _btnMute.SetActiveHighlight(state == AlarmStateNames.Muted);

        _btnTailbox.Visibility = _prefs.ShowTailboxButton ? ViewStates.Visible : ViewStates.Gone;
        RefreshServiceUiControls();
        RefreshFooter();
    }

    private void RefreshFooter()
    {
        string shakeText = _prefs.ShakeEnabled ? "ON" : "OFF";
        string autoText = _prefs.AutoInductionEnabled ? $"{_prefs.AutoInductionIntervalSec}s" : "OFF";
        string meta = $"ID: {_prefs.PhoneIdentity} · Agitar: {shakeText} · Auto 0xE0: {autoText}";

        _footerStatusText.Text = _liveStatusMessage;
        _footerMetaText.Text = meta;
    }

    private void RefreshControlMode()
    {
        bool useFob = _prefs.UseKeyFobHome;
        _fobModeContainer.Visibility = useFob ? ViewStates.Visible : ViewStates.Gone;
        _classicModeScroll.Visibility = useFob ? ViewStates.Gone : ViewStates.Visible;
    }

    private void RefreshFobBtn3Selector()
    {
        bool useTailbox = _prefs.FobButton3UseTailbox;
        StyleTogglePill(_fobBtn3OptMute, !useTailbox, UiHelpers.AccentCyan);
        StyleTogglePill(_fobBtn3OptTailbox, useTailbox, UiHelpers.AccentCyan);
    }

    private void SavePlateInfo()
    {
        _prefs.PlateVehicle = _plateVehicleEdit.Text ?? string.Empty;
        _prefs.PlateYear = _plateYearEdit.Text ?? string.Empty;
        _prefs.PlateNumber = _plateNumberEdit.Text ?? string.Empty;
        _prefs.PlateColor = _plateColorEdit.Text ?? string.Empty;
        _prefs.PlateVin = _plateVinEdit.Text ?? string.Empty;
        _prefs.PlateOwner = _plateOwnerEdit.Text ?? string.Empty;
        _prefs.SaveActiveProfileFromCurrentPrefs();

        LoadSettingsValues();
        RefreshAllUi();
        HideSoftKeyboard();
        Toast.MakeText(this, "Placa del control actualizada", ToastLength.Short)?.Show();
    }

    private void RefreshHeaderVehicleTitle()
    {
        List<VehicleProfile> profiles = _prefs.GetVehicleProfiles();
        if (profiles.Count <= 1)
        {
            _headerTitle.Text = "CAR ALARM";
            return;
        }

        VehicleProfile active = _prefs.GetActiveProfile();
        _headerTitle.Text = $"CAR ALARM · {active.Plate} ▾";
    }

    private void HandleHeaderVehicleSwitchClick()
    {
        List<VehicleProfile> profiles = _prefs.GetVehicleProfiles();
        if (profiles.Count <= 1)
        {
            return;
        }

        string activeId = _prefs.ActiveProfileId;
        string[] labels = profiles.Select(p => $"{p.Vehicle} ({p.Plate})").ToArray();
        int checkedIdx = Math.Max(0, profiles.FindIndex(p => p.ProfileId == activeId));

        new AlertDialog.Builder(this)
            .SetTitle("Seleccionar vehículo")!
            .SetSingleChoiceItems(labels, checkedIdx, (sender, args) =>
            {
                if (args.Which >= 0 && args.Which < profiles.Count)
                {
                    _prefs.SelectVehicleProfile(profiles[args.Which].ProfileId);
                    LoadSettingsValues();
                    RefreshAllUi();
                    Toast.MakeText(this, $"Perfil activo: {profiles[args.Which].Vehicle}", ToastLength.Short)?.Show();
                }
                (sender as Dialog)?.Dismiss();
            })!
            .SetNegativeButton("Cancelar", (_, _) => { })!
            .Show();
    }

    private void RefreshVehicleProfilesUi()
    {
        _profilesListContainer.RemoveAllViews();
        List<VehicleProfile> profiles = _prefs.GetVehicleProfiles();
        string activeId = _prefs.ActiveProfileId;

        foreach (VehicleProfile p in profiles)
        {
            bool isActive = p.ProfileId == activeId;
            string label = $"{p.Vehicle} · {p.Plate}  ({p.PhoneIdentity})";
            TextView pill = CreatePillToggleButton(label, () =>
            {
                if (!isActive)
                {
                    _prefs.SelectVehicleProfile(p.ProfileId);
                    LoadSettingsValues();
                    RefreshAllUi();
                    Toast.MakeText(this, $"Perfil activo: {p.Vehicle}", ToastLength.Short)?.Show();
                }
            });
            pill.TextAlignment = TextAlignment.TextStart;
            pill.Gravity = GravityFlags.CenterVertical | GravityFlags.Start;
            pill.SetPadding(UiHelpers.Dp(this, 12), UiHelpers.Dp(this, 10), UiHelpers.Dp(this, 12), UiHelpers.Dp(this, 10));
            StyleTogglePill(pill, isActive, UiHelpers.AccentCyan);
            _profilesListContainer.AddView(pill, MarginBottom(6));
        }

        _deleteProfileBtn.Visibility = profiles.Count > 1 ? ViewStates.Visible : ViewStates.Gone;
    }

    private void CreateNewVehicleProfileFromUi()
    {
        VehicleProfile created = _prefs.CreateNewVehicleProfile();
        LoadSettingsValues();
        RefreshAllUi();
        Toast.MakeText(this, $"Nuevo perfil creado ({created.PhoneIdentity}). Edita sus datos abajo y guarda.", ToastLength.Long)?.Show();
    }

    private void ConfirmDeleteActiveProfile()
    {
        List<VehicleProfile> profiles = _prefs.GetVehicleProfiles();
        if (profiles.Count <= 1)
        {
            return;
        }

        VehicleProfile active = _prefs.GetActiveProfile();
        new AlertDialog.Builder(this)
            .SetTitle("Eliminar perfil")!
            .SetMessage($"¿Eliminar el perfil «{active.Vehicle} ({active.Plate})»?")!
            .SetPositiveButton("Eliminar", (_, _) =>
            {
                if (_prefs.DeleteActiveVehicleProfile())
                {
                    LoadSettingsValues();
                    RefreshAllUi();
                    Toast.MakeText(this, "Perfil eliminado", ToastLength.Short)?.Show();
                }
            })!
            .SetNegativeButton("Cancelar", (_, _) => { })!
            .Show();
    }

    private void StartClockLoop()
    {
        StopClockLoop();
        _clockTick = () =>
        {
            _clockText.Text = DateTime.Now.ToString("HH:mm:ss");
            if (_clockTick is not null)
            {
                _clockHandler.PostDelayed(_clockTick, 1000);
            }
        };
        _clockTick();
    }

    private void StopClockLoop()
    {
        _clockHandler.RemoveCallbacksAndMessages(null);
        _clockTick = null;
    }

    // -------------------------------------------------------------------------
    // BUILDERS DE WIDGETS NOVADOMOS
    // -------------------------------------------------------------------------
    private LinearLayout CreateTwoColumnRow(View left, View right, int rowHeightPx)
    {
        int dp5 = UiHelpers.Dp(this, 5);
        var row = new LinearLayout(this)
        {
            Orientation = Orientation.Horizontal,
        };
        var lpLeft = new LinearLayout.LayoutParams(0, rowHeightPx, 1f);
        lpLeft.SetMargins(0, 0, dp5, 0);
        var lpRight = new LinearLayout.LayoutParams(0, rowHeightPx, 1f);
        lpRight.SetMargins(dp5, 0, 0, 0);

        row.AddView(left, lpLeft);
        row.AddView(right, lpRight);
        return row;
    }

    private LinearLayout CreateSectionCard(string title, Color headingAccent)
    {
        int dp14 = UiHelpers.Dp(this, 14);
        var card = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical,
        };
        card.SetPadding(dp14, dp14, dp14, dp14);
        card.Background = UiHelpers.CreateGlassCard(this, cornerDp: 18f);

        TextView head = UiHelpers.CreateText(this, title, 11.5f, headingAccent, UiHelpers.FontBold);
        head.LetterSpacing = 0.06f;
        head.SetPadding(0, 0, 0, UiHelpers.Dp(this, 8));
        card.AddView(head);
        return card;
    }

    private LinearLayout.LayoutParams MarginBottom(int dp) =>
        new(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = UiHelpers.Dp(this, dp),
        };

    private LinearLayout.LayoutParams CreateRowWeightParams(int leftDp, int rightDp)
    {
        var lp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        lp.SetMargins(UiHelpers.Dp(this, leftDp), 0, UiHelpers.Dp(this, rightDp), 0);
        return lp;
    }

    private TextView CreateLabelText(string text)
    {
        TextView tv = UiHelpers.CreateText(this, text, 12f, UiHelpers.TextSecondary, UiHelpers.FontRegular);
        tv.SetPadding(0, UiHelpers.Dp(this, 2), 0, UiHelpers.Dp(this, 6));
        return tv;
    }

    private TextView CreateBodyText(string text)
    {
        TextView tv = UiHelpers.CreateText(this, text, 12.2f, UiHelpers.TextSecondary, UiHelpers.FontRegular);
        tv.SetLineSpacing(UiHelpers.Dp(this, 2), 1.12f);
        tv.SetPadding(0, 0, 0, UiHelpers.Dp(this, 6));
        return tv;
    }

    private void AddBadgeInfoRow(LinearLayout parent, string badge, string description, Color badgeAccent)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(0, UiHelpers.Dp(this, 4), 0, UiHelpers.Dp(this, 4));

        TextView badgeView = UiHelpers.CreateHardwareBadge(this, badge, badgeAccent);
        badgeView.Gravity = GravityFlags.Center;
        var badgeLp = new LinearLayout.LayoutParams(UiHelpers.Dp(this, 96), ViewGroup.LayoutParams.WrapContent);
        badgeLp.SetMargins(0, 0, UiHelpers.Dp(this, 10), 0);
        row.AddView(badgeView, badgeLp);

        TextView descView = UiHelpers.CreateText(this, description, 12f, UiHelpers.TextPrimary, UiHelpers.FontRegular);
        row.AddView(descView, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        parent.AddView(row);
    }

    private (Switch SwitchControl, LinearLayout RowContainer) CreateSwitchRow(LinearLayout parent, string title, string subtitle)
    {
        int dp8 = UiHelpers.Dp(this, 8);
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(0, dp8, 0, dp8);

        var textCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        textCol.AddView(UiHelpers.CreateText(this, title, 13.5f, UiHelpers.TextPrimary, UiHelpers.FontMedium));
        TextView sub = UiHelpers.CreateText(this, subtitle, 11.5f, UiHelpers.TextSecondary, UiHelpers.FontRegular);
        sub.SetPadding(0, UiHelpers.Dp(this, 2), UiHelpers.Dp(this, 10), 0);
        textCol.AddView(sub);

        var sw = new Switch(this);
        UiHelpers.StyleNovaSwitch(this, sw);
        row.AddView(textCol, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        row.AddView(sw, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));

        parent.AddView(row);
        return (sw, row);
    }

    private EditText CreateStyledEditText(string hint, InputTypes inputType, int maxLength)
    {
        int dp10 = UiHelpers.Dp(this, 10);
        var et = new EditText(this)
        {
            Hint = hint,
            InputType = inputType,
            Typeface = UiHelpers.FontMono,
            ImeOptions = ImeAction.Done,
        };
        et.SetSingleLine(true);
        et.SetTextSize(ComplexUnitType.Sp, 14f);
        et.SetTextColor(UiHelpers.TextPrimary);
        et.SetHintTextColor(UiHelpers.TextMuted);
        et.SetPadding(dp10, dp10, dp10, dp10);
        et.SetFilters(new IInputFilter[] { new InputFilterLengthFilter(maxLength) });
        et.Background = UiHelpers.CreateRoundedCard(Color.Argb(200, 11, 17, 33), UiHelpers.CardBorder, 10f, this);
        return et;
    }

    private EditText CreateCodeRow(LinearLayout parent, string label, string hint)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(0, UiHelpers.Dp(this, 5), 0, UiHelpers.Dp(this, 5));

        TextView lbl = UiHelpers.CreateText(this, label, 12.5f, UiHelpers.TextPrimary, UiHelpers.FontRegular);
        row.AddView(lbl, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        EditText et = CreateStyledEditText(hint, InputTypes.TextFlagCapCharacters | InputTypes.TextFlagNoSuggestions, 6);
        et.Gravity = GravityFlags.Center;
        row.AddView(et, new LinearLayout.LayoutParams(UiHelpers.Dp(this, 92), ViewGroup.LayoutParams.WrapContent));

        parent.AddView(row);
        return et;
    }

    private EditText CreateTextRow(LinearLayout parent, string label, string hint, int maxLength)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(0, UiHelpers.Dp(this, 5), 0, UiHelpers.Dp(this, 5));

        TextView lbl = UiHelpers.CreateText(this, label, 12.5f, UiHelpers.TextPrimary, UiHelpers.FontRegular);
        row.AddView(lbl, new LinearLayout.LayoutParams(UiHelpers.Dp(this, 86), ViewGroup.LayoutParams.WrapContent));

        EditText et = CreateStyledEditText(hint, InputTypes.TextFlagCapCharacters | InputTypes.TextFlagNoSuggestions, maxLength);
        row.AddView(et, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        parent.AddView(row);
        return et;
    }

    private TextView CreateActionPillButton(string text, Color accent, Action onClick)
    {
        var btn = UiHelpers.CreateText(this, text, 12.5f, UiHelpers.TextPrimary, UiHelpers.FontBold);
        btn.Gravity = GravityFlags.Center;
        btn.SetPadding(UiHelpers.Dp(this, 12), UiHelpers.Dp(this, 11), UiHelpers.Dp(this, 12), UiHelpers.Dp(this, 11));
        btn.Background = UiHelpers.CreateRoundedCard(
            Color.Argb(36, accent.R, accent.G, accent.B),
            Color.Argb(190, accent.R, accent.G, accent.B),
            12f,
            this);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private TextView CreatePillToggleButton(string text, Action onClick)
    {
        var tv = UiHelpers.CreateText(this, text, 11.5f, UiHelpers.TextSecondary, UiHelpers.FontMedium);
        tv.Gravity = GravityFlags.Center;
        tv.SetPadding(UiHelpers.Dp(this, 8), UiHelpers.Dp(this, 9), UiHelpers.Dp(this, 8), UiHelpers.Dp(this, 9));
        tv.Click += (_, _) => onClick();
        return tv;
    }

    private void StyleTogglePill(TextView pill, bool active, Color accent)
    {
        pill.SetTextColor(active ? UiHelpers.TextPrimary : UiHelpers.TextSecondary);
        pill.Typeface = active ? UiHelpers.FontBold : UiHelpers.FontMedium;
        pill.Background = UiHelpers.CreateRoundedCard(
            active ? Color.Argb(46, accent.R, accent.G, accent.B) : Color.Argb(180, 15, 23, 42),
            active ? accent : UiHelpers.CardBorder,
            10f,
            this);
    }

    private sealed class BluetoothStateReceiver : BroadcastReceiver
    {
        private readonly MainActivity _activity;

        public BluetoothStateReceiver(MainActivity activity)
        {
            _activity = activity;
        }

        public override void OnReceive(Context? context, Intent? intent)
        {
            _activity.RefreshAllUi();
        }
    }

    private enum NavIconKind
    {
        Control,
        Copilot,
        Functions,
        Manual,
        Settings,
    }

    private sealed class NavTabButton : LinearLayout
    {
        private readonly NavIconView _iconView;
        private readonly TextView _labelView;

        public NavTabButton(Context context, string label, NavIconKind kind) : base(context)
        {
            Orientation = Orientation.Vertical;
            SetGravity(GravityFlags.CenterHorizontal);
            SetPadding(UiHelpers.Dp(context, 4), UiHelpers.Dp(context, 4), UiHelpers.Dp(context, 4), UiHelpers.Dp(context, 2));
            Clickable = true;
            Focusable = true;

            _iconView = new NavIconView(context, kind);
            AddView(_iconView, new LayoutParams(UiHelpers.Dp(context, 24), UiHelpers.Dp(context, 22)));

            _labelView = UiHelpers.CreateText(context, label, 11f, UiHelpers.TextSecondary, UiHelpers.FontMedium);
            _labelView.Gravity = GravityFlags.Center;
            _labelView.SetPadding(0, UiHelpers.Dp(context, 2), 0, 0);
            AddView(_labelView, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        }

        public void SetSelectedState(bool selected)
        {
            Color tint = selected ? UiHelpers.AccentCyan : UiHelpers.TextSecondary;
            _iconView.SetTint(tint, selected);
            _labelView.SetTextColor(tint);
            _labelView.Typeface = selected ? UiHelpers.FontBold : UiHelpers.FontMedium;
        }
    }

    private sealed class NavIconView : View
    {
        private readonly NavIconKind _kind;
        private readonly Paint _paint = new(PaintFlags.AntiAlias);
        private Color _tint = UiHelpers.TextSecondary;
        private bool _selected;

        public NavIconView(Context context, NavIconKind kind) : base(context)
        {
            _kind = kind;
        }

        public void SetTint(Color tint, bool selected)
        {
            _tint = tint;
            _selected = selected;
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
            float cx = w * 0.5f;
            float cy = h * 0.5f;
            float r = Math.Min(w, h) * 0.36f;

            _paint.Reset();
            _paint.AntiAlias = true;
            _paint.SetStyle(Paint.Style.Stroke);
            _paint.StrokeCap = Paint.Cap.Round;
            _paint.StrokeJoin = Paint.Join.Round;
            _paint.StrokeWidth = (_selected ? 2.1f : 1.7f) * dp;
            _paint.Color = _tint;

            switch (_kind)
            {
                case NavIconKind.Control:
                {
                    var path = new Android.Graphics.Path();
                    path.MoveTo(cx, cy - r * 0.88f);
                    path.LineTo(cx + r * 0.85f, cy - r * 0.42f);
                    path.LineTo(cx + r * 0.72f, cy + r * 0.35f);
                    path.LineTo(cx, cy + r * 0.88f);
                    path.LineTo(cx - r * 0.72f, cy + r * 0.35f);
                    path.LineTo(cx - r * 0.85f, cy - r * 0.42f);
                    path.Close();
                    canvas.DrawPath(path, _paint);
                    break;
                }
                case NavIconKind.Copilot:
                {
                    // Icono microchip / modulo ESP32
                    float half = r * 0.56f;
                    canvas.DrawRoundRect(new RectF(cx - half, cy - half, cx + half, cy + half), 2.5f * dp, 2.5f * dp, _paint);
                    float pin = r * 0.28f;
                    float off = half * 0.45f;
                    canvas.DrawLine(cx - off, cy - half, cx - off, cy - half - pin, _paint);
                    canvas.DrawLine(cx + off, cy - half, cx + off, cy - half - pin, _paint);
                    canvas.DrawLine(cx - off, cy + half, cx - off, cy + half + pin, _paint);
                    canvas.DrawLine(cx + off, cy + half, cx + off, cy + half + pin, _paint);
                    canvas.DrawLine(cx - half, cy - off, cx - half - pin, cy - off, _paint);
                    canvas.DrawLine(cx - half, cy + off, cx - half - pin, cy + off, _paint);
                    canvas.DrawLine(cx + half, cy - off, cx + half + pin, cy - off, _paint);
                    canvas.DrawLine(cx + half, cy + off, cx + half + pin, cy + off, _paint);
                    break;
                }
                case NavIconKind.Functions:
                {
                    float g = r * 0.16f;
                    float box = r * 0.68f;
                    canvas.DrawRoundRect(new RectF(cx - g - box, cy - g - box, cx - g, cy - g), 1.5f * dp, 1.5f * dp, _paint);
                    canvas.DrawRoundRect(new RectF(cx + g, cy - g - box, cx + g + box, cy - g), 1.5f * dp, 1.5f * dp, _paint);
                    canvas.DrawRoundRect(new RectF(cx - g - box, cy + g, cx - g, cy + g + box), 1.5f * dp, 1.5f * dp, _paint);
                    canvas.DrawRoundRect(new RectF(cx + g, cy + g, cx + g + box, cy + g + box), 1.5f * dp, 1.5f * dp, _paint);
                    break;
                }
                case NavIconKind.Manual:
                {
                    canvas.DrawRoundRect(new RectF(cx - r * 0.76f, cy - r * 0.84f, cx + r * 0.76f, cy + r * 0.84f), 2f * dp, 2f * dp, _paint);
                    canvas.DrawLine(cx - r * 0.38f, cy - r * 0.3f, cx + r * 0.38f, cy - r * 0.3f, _paint);
                    canvas.DrawLine(cx - r * 0.38f, cy + r * 0.08f, cx + r * 0.38f, cy + r * 0.08f, _paint);
                    canvas.DrawLine(cx - r * 0.38f, cy + r * 0.45f, cx + r * 0.15f, cy + r * 0.45f, _paint);
                    break;
                }
                case NavIconKind.Settings:
                {
                    canvas.DrawLine(cx - r * 0.8f, cy - r * 0.44f, cx + r * 0.8f, cy - r * 0.44f, _paint);
                    canvas.DrawCircle(cx - r * 0.28f, cy - r * 0.44f, r * 0.2f, _paint);
                    canvas.DrawLine(cx - r * 0.8f, cy + r * 0.05f, cx + r * 0.8f, cy + r * 0.05f, _paint);
                    canvas.DrawCircle(cx + r * 0.32f, cy + r * 0.05f, r * 0.2f, _paint);
                    canvas.DrawLine(cx - r * 0.8f, cy + r * 0.54f, cx + r * 0.8f, cy + r * 0.54f, _paint);
                    canvas.DrawCircle(cx - r * 0.1f, cy + r * 0.54f, r * 0.2f, _paint);
                    break;
                }
            }
        }
    }
}
