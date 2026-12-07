using SMSForwarder.Models;
using SMSForwarder.Pages;
using SMSForwarder.Services;

namespace SMSForwarder.Tests;

// Los caminos de error y los casos raros de las pantallas: que un fallo se diga (o se registre) y
// la pantalla siga, en vez de cerrar la app.

/// <summary>Un dispositivo de un fabricante dado (o cuyo fabricante no se puede leer).</summary>
internal sealed class MakerDevice(string? manufacturer, bool throws = false) : IDeviceSettings
{
    public string? Manufacturer => throws ? throw new InvalidOperationException("sin Build") : manufacturer;
    public bool SdkAtLeastM => true;
    public bool? IsIgnoringBatteryOptimizations() => true;
    public void OpenComponent(string package, string activity) { }
    public void OpenAppDetails() { }
    public void OpenIgnoreBatteryOptimizations() { }
    public Task<PermissionStatus> CheckSmsAsync() => Task.FromResult(PermissionStatus.Granted);
    public Task<PermissionStatus> RequestSmsAsync() => Task.FromResult(PermissionStatus.Granted);
    public bool ShouldShowSmsRationale() => false;
}

public sealed class PermissionServiceAutostartTests : IDisposable
{
    private readonly AppHarness _h = new();

    public PermissionServiceAutostartTests() => ((IApplication)_h.App).CreateWindow(null);

    public void Dispose() => _h.Dispose();

    [Theory]
    [InlineData("Xiaomi", "perm.autostart_xiaomi")]
    [InlineData("HUAWEI", "perm.autostart_huawei")]
    [InlineData("OPPO", "perm.autostart_perms")]
    [InlineData("vivo", "perm.autostart_perms")]
    [InlineData("OnePlus", "perm.autostart_perms")]
    [InlineData("samsung", "perm.autostart_samsung")]
    [InlineData("Google", "perm.autostart_other")]
    public async Task Cada_fabricante_tiene_su_explicacion_y_se_abre_su_ajuste(string manufacturer, string key)
    {
        SmsPermissions.Device = new MakerDevice(manufacturer);
        _h.AlertAnswers.Enqueue(true);   // abrir el ajuste

        await new PermissionService(_h.Localization).CheckAndRequestAllPermissionsAsync();

        var autostart = Assert.Single(_h.Alerts, a => a.Title == _h.Localization.GetString("diagnostics.autostart_title"));
        Assert.Contains(_h.Localization.GetString(key), autostart.Message);
        Assert.Contains(typeof(SmsPermissions.AutoStartPermission), _h.Requested);
    }

    [Fact]
    public async Task El_estado_dice_el_fabricante_y_un_fallo_se_explica()
    {
        SmsPermissions.Device = new MakerDevice("Xiaomi");
        await new PermissionService(_h.Localization).ShowPermissionStatusAsync();
        Assert.Contains("Xiaomi", Assert.Single(_h.Alerts).Message);

        SmsPermissions.Device = new MakerDevice(null, throws: true);
        await new PermissionService(_h.Localization).CheckAndRequestAllPermissionsAsync();
        Assert.Contains(_h.Alerts, a => a.Message == string.Format(_h.Localization.GetString("perm.autostart_error"), "sin Build"));
    }
}

public sealed class DiagnosticsEdgeTests : IDisposable
{
    private readonly AppHarness _h = new();

    public DiagnosticsEdgeTests() => ((IApplication)_h.App).CreateWindow(null);

    public void Dispose() => _h.Dispose();

    /// <summary>Avisos que fallan al enseñarse (la pantalla tiene que seguir y decirlo).</summary>
    private void FailAlertsWith(string message)
    {
        AppPlatform.AlertHandler = (_, title, text, accept, cancel) =>
        {
            if (text == message) throw new InvalidOperationException("aviso roto");
            _h.Alerts.Add(new Shown(title, text, accept, cancel));
            return Task.FromResult(_h.AlertAnswers.Count > 0 && _h.AlertAnswers.Dequeue());
        };
    }

    [Fact]
    public async Task Configurar_todo_dice_lo_que_falta()
    {
        _h.Permissions[typeof(SmsPermissions.ReceiveSms)] = PermissionStatus.Denied;
        var page = new DiagnosticsPage(_h.Logging, _h.Localization);

        Ui.Call(page, "OnConfigureAllPermissionsClicked", null, EventArgs.Empty);

        await Ui.Until(() => _h.Alerts.Any(a => a.Message == _h.Localization.GetString("diagnostics.some_not_configured")));
    }

    [Fact]
    public async Task Si_algo_falla_al_comprobar_configurar_o_la_bateria_se_dice()
    {
        var page = new DiagnosticsPage(_h.Logging, _h.Localization);

        FailAlertsWith(_h.Localization.GetString("diagnostics.all_configured"));
        Ui.Call(page, "OnConfigureAllPermissionsClicked", null, EventArgs.Empty);
        await Ui.Until(() => _h.Alerts.Any(a => a.Message == _h.Localization.GetString("diagnostics.configure_error")));

        FailAlertsWith(_h.Localization.GetString("diagnostics.battery_ok"));
        Ui.Call(page, "OnBatteryOptimizationClicked", null, EventArgs.Empty);
        await Ui.Until(() => _h.Alerts.Any(a => a.Message == _h.Localization.GetString("diagnostics.battery_error")));

        // El estado lo enseña PermissionService, que se traga sus errores salvo el del propio aviso de error.
        AppPlatform.AlertHandler = (_, title, text, accept, cancel) =>
        {
            if (title == _h.Localization.GetString("perm.status_title") || text.StartsWith(_h.Localization.GetString("perm.status_error")[..10]))
                throw new InvalidOperationException("aviso roto");
            _h.Alerts.Add(new Shown(title, text, accept, cancel));
            return Task.FromResult(false);
        };
        Ui.Call(page, "OnCheckPermissionsClicked", null, EventArgs.Empty);
        await Ui.Until(() => _h.Alerts.Any(a => a.Message == _h.Localization.GetString("diagnostics.check_error")));
        Assert.Contains("Error al verificar permisos", File.ReadAllText(Path.Combine(FileSystem.AppDataDirectory, "sms_forwarder.log")));
    }

    [Fact]
    public async Task Si_el_registro_esta_bloqueado_no_se_puede_vaciar_y_se_dice()
    {
        _h.Logging.LogInfo("algo");
        var page = new DiagnosticsPage(_h.Logging, _h.Localization);
        var log = Path.Combine(FileSystem.AppDataDirectory, "sms_forwarder.log");

        using (new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Ui.Call(page, "OnClearLogsClicked", null, EventArgs.Empty);
            await Ui.Until(() => _h.Alerts.Count == 1);
        }

        Assert.StartsWith(string.Format(_h.Localization.GetString("diagnostics.clear_error"), "")[..8], _h.Alerts[0].Message);
        Assert.True(File.Exists(log));
    }
}

public sealed class MessagesEdgeTests : IDisposable
{
    private readonly AppHarness _h = new();

    public void Dispose() => _h.Dispose();

    private async Task<MessagesPage> OpenAsync()
    {
        var page = new MessagesPage(_h.Store, _h.Localization);
        Ui.Call(page, "OnAppearing");
        await Task.Delay(20);
        return page;
    }

    [Fact]
    public async Task Si_no_se_puede_preguntar_el_permiso_la_lista_queda_vacia()
    {
        _h.Store.Inbox.Add(new SmsMessageItem { Id = 1, Address = "Ana", Body = "hola", IsInbox = true });
        AppPlatform.CheckPermission = _ => throw new InvalidOperationException("sin actividad");

        var page = await OpenAsync();

        Assert.Empty(Ui.Field<System.Collections.ObjectModel.ObservableCollection<SmsMessageItem>>(page, "_messages"));
    }

    [Fact]
    public async Task Si_no_se_puede_marcar_leido_el_detalle_se_abre_igual()
    {
        var unread = new SmsMessageItem { Id = 1, Address = "Ana", Body = "hola", IsInbox = true, IsRead = false };
        _h.Store.Inbox.Add(unread);
        var page = await OpenAsync();
        _h.Store.MarkReadThrows = new UnauthorizedAccessException("no es la predeterminada");

        Ui.Call(page, "OnMessageSelected", null, Ui.Selection(unread));

        await Ui.Until(() => _h.Navigations.Count == 1);
        Assert.False(unread.IsRead);
    }

    [Fact]
    public async Task Si_no_se_sabe_si_puede_ser_la_predeterminada_no_se_ofrece()
    {
        _h.Store.IsDefaultSmsApp = false;
        _h.Store.CanBeDefaultThrows = true;

        var page = await OpenAsync();

        Assert.False(Ui.Field<VisualElement>(page, "DefaultAppBanner").IsVisible);
    }

    [Fact]
    public async Task Las_pestanas_se_ajustan_al_ancho_que_tengan()
    {
        var page = await OpenAsync();
        var grid = Ui.Field<Grid>(page, "TabsGrid");

        // Sin dispositivo no hay medida del texto (0): cabe con la letra de diseno.
        grid.Layout(new Rect(0, 0, 320, 48));
        grid.Layout(new Rect(0, 0, 320, 48));   // mismo ancho: no se vuelve a medir
        grid.Layout(new Rect(0, 0, 200, 48));

        Assert.Equal(14, Ui.Field<Button>(page, "InboxButton").FontSize);
        Assert.Equal(14, Ui.Field<Button>(page, "SentButton").FontSize);
        Assert.Equal(200, Ui.Field<double>(page, "_tabsFittedForWidth"));
    }
}

public sealed class ComposeAndDetailEdgeTests : IDisposable
{
    private readonly AppHarness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public async Task Cancelar_la_redaccion_con_la_navegacion_rota_no_cierra_la_app()
    {
        var page = new ComposePage(_h.Store, _h.Contacts, _h.Localization);
        var tried = 0;
        AppPlatform.GoToHandler = (_, _) => { tried++; throw new InvalidOperationException("sin Shell"); };

        Ui.Call(page, "OnCancelClicked", null, EventArgs.Empty);

        await Ui.Until(() => tried == 1);
        Assert.Empty(_h.Alerts);
    }

    [Fact]
    public async Task Enviar_sin_poder_preguntar_el_permiso_no_envia()
    {
        var page = new ComposePage(_h.Store, _h.Contacts, _h.Localization);
        page.ApplyQueryAttributes(new Dictionary<string, object> { ["to"] = "600111222", ["body"] = "hola" });
        AppPlatform.CheckPermission = _ => throw new InvalidOperationException("sin actividad");

        Ui.Call(page, "OnSendClicked", null, EventArgs.Empty);

        await Ui.Until(() => _h.Alerts.Count == 1);
        Assert.Empty(_h.Store.SentNow);
    }

    private MessageDetailPage Detail(string address = "600111222")
    {
        var page = new MessageDetailPage(_h.Localization, _h.Logging, _h.Contacts);
        page.ApplyQueryAttributes(new Dictionary<string, object> { ["message"] = new SmsMessageItem { Address = address, Body = "hola" } });
        return page;
    }

    [Fact]
    public async Task Reenviar_con_la_navegacion_rota_lo_dice()
    {
        var page = Detail();
        _h.Answers.Enqueue(_h.Localization.GetString("messages.forward_other_recipient"));
        AppPlatform.GoToHandler = (_, _) => throw new InvalidOperationException("sin Shell");

        Ui.Call(page, "OnForwardClicked", null, EventArgs.Empty);

        await Ui.Until(() => _h.Alerts.Count == 1);
        Assert.Equal("sin Shell", _h.Alerts[0].Message);
    }

    [Fact]
    public async Task Configurar_el_reenvio_si_falla_el_aviso_final_lo_dice()
    {
        DestinationStore.Items.Add(new ForwardDestination { Phone = "699000000", Keywords = ["codigo"] });
        var page = Detail("BANCO");
        _h.Answers.Enqueue("699000000");
        _h.Answers.Enqueue(string.Format(_h.Localization.GetString("messages.forward_all_from"), "BANCO"));
        var done = string.Format(_h.Localization.GetString("messages.forward_done_words"), "699000000", "BANCO", "codigo");
        AppPlatform.AlertHandler = (_, title, text, accept, cancel) =>
        {
            if (text == done) throw new InvalidOperationException("aviso roto");
            _h.Alerts.Add(new Shown(title, text, accept, cancel));
            return Task.FromResult(true);
        };

        Ui.Call(page, "OnForwardRuleClicked", null, EventArgs.Empty);

        await Ui.Until(() => _h.Alerts.Any(a => a.Message == "aviso roto"));
        // La regla se quedo puesta: solo fallo el aviso.
        Assert.Equal(["BANCO"], Assert.Single(DestinationStore.Items).Senders);
    }
}

public sealed class SettingsEdgeTests : IDisposable
{
    private readonly AppHarness _h = new();

    public void Dispose() => _h.Dispose();

    private MainPage NewPage() => new(_h.Logging, _h.Contacts, _h.Localization);

    [Theory]
    [InlineData("en-US", "Error adding the number")]
    [InlineData("es-ES", "Error al agregar el número")]
    public void Anadir_si_falla_el_aviso_de_duplicado_lo_dice(string language, string expected)
    {
        _h.Localization.SetLanguage(language);
        var page = NewPage();
        Ui.Field<Entry>(page, "PhoneEntry").Text = "600111222";
        Ui.Call(page, "OnAddClicked", null, EventArgs.Empty);
        AppPlatform.AlertHandler = (_, title, text, accept, cancel) =>
        {
            if (title is "Duplicate number" or "Número duplicado") throw new InvalidOperationException("aviso roto");
            _h.Alerts.Add(new Shown(title, text, accept, cancel));
            return Task.FromResult(false);
        };

        Ui.Field<Entry>(page, "PhoneEntry").Text = "600 111 222";
        Ui.Call(page, "OnAddClicked", null, EventArgs.Empty);

        Assert.Equal(expected, Assert.Single(_h.Alerts).Message);
        Assert.Single(DestinationStore.Items);
    }

    [Theory]
    [InlineData("en-US", "Error deleting the number")]
    [InlineData("es-ES", "Error al eliminar el número")]
    public async Task Borrar_si_falla_la_confirmacion_lo_dice_y_no_borra(string language, string expected)
    {
        _h.Localization.SetLanguage(language);
        var page = NewPage();
        var destination = new ForwardDestination { Phone = "600111222" };
        DestinationStore.Items.Add(destination);
        AppPlatform.AlertHandler = (_, title, text, accept, cancel) =>
        {
            if (title == _h.Localization.GetString("main.delete")) throw new InvalidOperationException("aviso roto");
            _h.Alerts.Add(new Shown(title, text, accept, cancel));
            return Task.FromResult(false);
        };

        Ui.Call(page, "OnDeleteClicked", new ImageButton { CommandParameter = destination }, EventArgs.Empty);

        await Ui.Until(() => _h.Alerts.Count == 1);
        Assert.Equal(expected, _h.Alerts[0].Message);
        Assert.Single(DestinationStore.Items);
    }
}

public sealed class ShellAndAboutEdgeTests : IDisposable
{
    private readonly AppHarness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public async Task Atras_en_el_buzon_seleccionando_sale_de_la_seleccion_y_en_una_pantalla_apilada_vuelve()
    {
        var shell = (AppShell)((Window)((IApplication)_h.App).CreateWindow(null)).Page!;
        var messages = new MessagesPage(_h.Store, _h.Localization);
        await shell.Navigation.PushAsync(messages);
        Ui.Call(messages, "OnSelectModeClicked", null, EventArgs.Empty);
        Assert.True(messages.IsSelecting);

        Assert.True(shell.SendBackButtonPressed());

        Assert.False(messages.IsSelecting);
        Assert.Same(messages, shell.Navigation.NavigationStack.Last());

        // Ya sin seleccion, atras vuelve a la pantalla anterior (la deja el Shell).
        shell.SendBackButtonPressed();
    }

    [Fact]
    public void El_menu_cambia_de_idioma_con_la_app()
    {
        var shell = (AppShell)((Window)((IApplication)_h.App).CreateWindow(null)).Page!;
        // Sin contenedor de la app (pruebas) el Shell usa su propio servicio de idioma.
        var localization = Ui.Field<ILocalizationService>(shell, "_localizationService");
        localization.SetLanguage("es-ES");
        Assert.Equal("Mensajes", Ui.Field<FlyoutItem>(shell, "MessagesItem").Title);
        localization.SetLanguage("en-US");
        Assert.Equal("Messages", Ui.Field<FlyoutItem>(shell, "MessagesItem").Title);
    }

    [Fact]
    public void Acerca_de_sin_estilos_de_la_app_no_falla()
    {
        var page = new AboutPage(_h.Localization);
        Application.Current = null;   // sin la App (y sin sus estilos)

        Ui.Call(page, "OnSpanishClicked", null, EventArgs.Empty);

        Assert.Equal("es-ES", _h.Localization.CurrentLanguage);
    }
}

public class DefaultSmsRoleRaceTests
{
    /// <summary>El rol se concede entre la primera pregunta y la peticion (otra pantalla lo pidio).</summary>
    private sealed class GrantedMeanwhile : ISmsRoleHost
    {
        private int _asked;
        public bool SdkAtLeastQ => true;
        public bool HasTelephony => true;
        public bool HasRoleManager => true;
        public bool IsRoleAvailable => true;
        public bool IsRoleHeld => _asked++ > 0;
        public string? LegacyDefaultPackage => null;
        public string? PackageName => "com.socratic.smsforwarder";
        public int Started { get; private set; }
        public void StartRoleRequest(int requestCode) => Started++;
        public void StartLegacyRequest(int requestCode) => Started++;
    }

    [Fact]
    public async Task Si_el_rol_llega_mientras_se_pide_no_se_abre_el_dialogo()
    {
        var host = new GrantedMeanwhile();
        Assert.True(await DefaultSmsRole.RequestAsync(host));
        Assert.Equal(0, host.Started);
        Assert.False(DefaultSmsRole.IsRequestOpen);
    }
}

public class ReceiverFlowTests
{
    [Fact]
    public void Siendo_la_predeterminada_no_hace_nada_asi_no_se_reenvia_dos_veces()
    {
        var read = 0;
        var forwarded = new List<string>();
        IncomingSms.OnReceived(() => true, () => { read++; return [new SmsPart("Ana", "hola")]; },
            (_, _) => { }, (s, b) => forwarded.Add(b));
        Assert.Equal(0, read);
        Assert.Empty(forwarded);
    }

    [Fact]
    public void Junta_los_trozos_avisa_y_reenvia()
    {
        var calls = new List<string>();
        IncomingSms.OnReceived(() => false, () => [new SmsPart("BANCO", "Su codigo "), new SmsPart("BANCO", "es 1234")],
            (s, b) => calls.Add($"notify {s}: {b}"), (s, b) => calls.Add($"forward {s}: {b}"));
        Assert.Equal(["notify BANCO: Su codigo es 1234", "forward BANCO: Su codigo es 1234"], calls);
    }

    [Fact]
    public void El_mismo_SMS_dos_veces_da_un_solo_aviso_y_un_solo_reenvio()
    {
        // 2026-11-27, Xiaomi sin ser la predeterminada y con la app abierta: dos avisos iguales (ids
        // 2000 y 2001), porque el receptor del manifiesto y el que registraba la actividad veian el
        // mismo SMS y el filtro de duplicados solo estaba en el reenvio.
        var calls = new List<string>();
        var log = new List<string>();
        var duplicates = new DuplicateFilter(TimeSpan.FromSeconds(5));
        var now = new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc);
        void Receive(string body, DateTime at) => IncomingSms.OnReceived(() => false, () => [new SmsPart("600111222", body)],
            (s, b) => calls.Add($"notify {b}"), (s, b) => calls.Add($"forward {b}"), log.Add, duplicates, () => at);

        Receive("hola", now);
        Receive("hola", now.AddMilliseconds(30));
        Assert.Equal(["notify hola", "forward hola"], calls);
        Assert.Equal("[SmsReceiver] Mensaje repetido: ni aviso ni reenvio.", Assert.Single(log));

        // Otro texto, o el mismo pasado el margen, si cuentan.
        Receive("adios", now.AddSeconds(1));
        Receive("hola", now.AddSeconds(10));
        Assert.Equal(["notify hola", "forward hola", "notify adios", "forward adios", "notify hola", "forward hola"], calls);
    }

    [Fact]
    public void Sin_pdu_o_con_error_no_reenvia_y_no_sale_del_receptor()
    {
        var calls = 0;
        IncomingSms.OnReceived(() => false, () => null, (_, _) => calls++, (_, _) => calls++);
        IncomingSms.OnReceived(() => false, () => [], (_, _) => calls++, (_, _) => calls++);
        var log = new List<string>();
        IncomingSms.OnReceived(() => throw new InvalidOperationException("sin rol"), () => null, (_, _) => calls++, (_, _) => calls++, log.Add);
        IncomingSms.OnReceived(() => false, () => throw new InvalidCastException("pdus"), (_, _) => calls++, (_, _) => calls++);
        Assert.Equal(0, calls);
        Assert.Equal("[SmsReceiver] Error: sin rol", Assert.Single(log));
    }

    [Fact]
    public void La_actividad_de_entrada_deja_la_peticion_abre_la_app_y_se_cierra()
    {
        var steps = new List<string>();
        ComposeRequest.Accept(() => "600111222", () => "hola", () => steps.Add("open"), () => steps.Add("finish"));
        Assert.Equal(["open", "finish"], steps);
        Assert.True(PendingCompose.TryTake(out var to, out var body));
        Assert.Equal(("600111222", "hola"), (to, body));

        var log = new List<string>();
        ComposeRequest.Accept(() => throw new InvalidOperationException("intent roto"), () => null, () => steps.Add("open"), () => steps.Add("finish"), log.Add);
        ComposeRequest.Accept(() => null, () => null, () => throw new InvalidOperationException("sin actividad"), () => steps.Add("finish"));
        Assert.Equal(["open", "finish", "finish", "finish"], steps);
        Assert.Equal("[ComposeSms] intent roto", Assert.Single(log));
        PendingCompose.TryTake(out _, out _);
    }

    [Fact]
    public void El_numero_de_la_fila_del_selector()
    {
        var cursor = new FakeCursorDisposable(["data1"], ["600 111 222"]);
        Assert.Equal("600 111 222", ContactPickerFlow.ReadColumn(cursor, "data1"));
        Assert.True(cursor.Disposed);

        Assert.Null(ContactPickerFlow.ReadColumn(null, "data1"));
        Assert.Null(ContactPickerFlow.ReadColumn(new FakeCursorDisposable(["data1"]), "data1"));   // sin filas
        Assert.Null(ContactPickerFlow.ReadColumn(new FakeCursorDisposable(["otra"], ["x"]), "data1"));
    }
}

public sealed class SmallScreenEdgeTests : IDisposable
{
    private readonly AppHarness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public async Task Un_contacto_que_no_se_puede_confirmar_queda_en_el_registro()
    {
        var page = new MainPage(_h.Logging, _h.Contacts, _h.Localization);
        _h.Contacts.Number = "600111222";
        AppPlatform.MainThreadHandler = _ => throw new InvalidOperationException("sin hilo principal");

        Ui.Call(page, "OnSelectFromContactsClicked", null, EventArgs.Empty);

        await Ui.Until(() => File.Exists(Path.Combine(FileSystem.AppDataDirectory, "sms_forwarder.log"))
            && File.ReadAllText(Path.Combine(FileSystem.AppDataDirectory, "sms_forwarder.log")).Contains("Error al procesar contacto seleccionado"));
        Assert.Single(DestinationStore.Items);   // el numero ya estaba anadido
    }

    [Fact]
    public async Task Seleccionar_otra_vez_sale_de_la_seleccion()
    {
        var page = new MessagesPage(_h.Store, _h.Localization);
        Ui.Call(page, "OnAppearing");
        await Task.Delay(20);
        Ui.Call(page, "OnSelectModeClicked", null, EventArgs.Empty);
        Assert.True(page.IsSelecting);
        Ui.Call(page, "OnSelectModeClicked", null, EventArgs.Empty);
        Assert.False(page.IsSelecting);
    }
}
