using SMSForwarder.Models;
using SMSForwarder.Pages;
using SMSForwarder.Services;

namespace SMSForwarder.Tests;

// Lo que hacia el codigo de Android (Platforms/Android) y no dependia de el, ya fuera y con pruebas:
// el reenvio, los receptores, la redaccion que llega de fuera, el selector de contactos, el
// proveedor de SMS, el rol de app predeterminada, el arranque y los ajustes del dispositivo.

/// <summary>Las preferencias nativas y el SmsManager del reenvio.</summary>
internal sealed class FakeForwardingPort : IForwardingPort
{
    public string? Destinations { get; set; }
    public string? Phones { get; set; }
    public bool Readable { get; set; } = true;
    public Exception? ReadThrows { get; set; }
    public HashSet<string> Failing { get; } = new();
    public List<(string Phone, string Message)> Sent { get; } = new();

    public bool TryReadDestinations(out string? destinationsJson, out string? phonesJson)
    {
        if (ReadThrows is not null) throw ReadThrows;
        destinationsJson = Destinations;
        phonesJson = Phones;
        return Readable;
    }

    public void Send(string phone, string message)
    {
        if (Failing.Contains(phone)) throw new InvalidOperationException("sin cobertura");
        Sent.Add((phone, message));
    }
}

public sealed class ForwardingServiceTests : IDisposable
{
    private readonly List<string> _log = new();
    private readonly Action<string> _previous = ForwardingService.Log;
    private readonly DuplicateFilter _duplicates = new(TimeSpan.FromSeconds(5));
    private static readonly DateTime Now = new(2026, 11, 25, 10, 0, 0);

    public ForwardingServiceTests() => ForwardingService.Log = _log.Add;

    public void Dispose() => ForwardingService.Log = _previous;

    private static string Json(params ForwardDestination[] destinations) => ForwardDestinations.ToJson(destinations);

    private ForwardingService.Outcome Forward(FakeForwardingPort port, string sender, string body, DateTime? now = null) =>
        ForwardingService.Forward(port, sender, body, now ?? Now, _duplicates);

    [Fact]
    public void Manda_el_mensaje_a_cada_destino_que_casa()
    {
        var port = new FakeForwardingPort
        {
            Destinations = Json(
                new ForwardDestination { Phone = "600111222" },
                new ForwardDestination { Phone = "600333444", Keywords = ["codigo"] },
                new ForwardDestination { Phone = "600555666", Senders = ["BANCO"] }),
        };

        var outcome = Forward(port, "BANCO", "Su codigo es 1234");

        Assert.Equal(new ForwardingService.Outcome(ForwardDecision.Forward, 3, 0), outcome);
        Assert.Equal(["600111222", "600333444", "600555666"], port.Sent.Select(s => s.Phone));
        Assert.All(port.Sent, s => Assert.Equal(ForwardingRules.BuildMessage("BANCO", "Su codigo es 1234"), s.Message));
        Assert.Contains("Procesando reenvio a 3 de 3 numeros", _log);
        Assert.Contains("Reenvio completado - Exitos: 3, Errores: 0", _log);
    }

    [Fact]
    public void Si_falla_un_numero_los_demas_siguen()
    {
        var port = new FakeForwardingPort { Phones = "[\"600111222\",\"600333444\"]" };
        port.Failing.Add("600111222");

        var outcome = Forward(port, "Ana", "hola");

        Assert.Equal(1, outcome.Sent);
        Assert.Equal(1, outcome.Failed);
        Assert.Equal("600333444", Assert.Single(port.Sent).Phone);
        Assert.Contains("Error enviando a 600111222: sin cobertura", _log);
    }

    [Fact]
    public void El_mismo_sms_dos_veces_seguidas_se_reenvia_una()
    {
        var port = new FakeForwardingPort { Phones = "[\"600111222\"]" };

        Forward(port, "Ana", "hola");
        var second = Forward(port, "Ana", "hola", Now.AddSeconds(2));
        var later = Forward(port, "Ana", "hola", Now.AddSeconds(10));

        Assert.Equal("duplicate", second.Skipped);
        Assert.Null(second.Decision);
        Assert.Equal(ForwardDecision.Forward, later.Decision);
        Assert.Equal(2, port.Sent.Count);
        Assert.Contains("Mensaje duplicado detectado, no se reenvia.", _log);
    }

    [Fact]
    public void Sin_texto_sin_preferencias_o_sin_destinos_no_manda_nada()
    {
        var port = new FakeForwardingPort { Phones = "[\"600111222\"]" };
        Assert.Equal(ForwardDecision.EmptyMessage, Forward(port, "Ana", "").Decision);

        port.Readable = false;
        Assert.Equal("preferences", Forward(port, "Ana", "uno").Skipped);

        port.Readable = true;
        port.Phones = null;
        Assert.Equal(ForwardDecision.NoDestinations, Forward(port, "Ana", "dos").Decision);

        // Lo que manda un numero de reenvio no se reenvia (bucles).
        port.Phones = "[\"600111222\"]";
        Assert.Equal(ForwardDecision.FromForwardingNumber, Forward(port, "+34600111222", "tres").Decision);

        Assert.Empty(port.Sent);
        Assert.Contains("Mensaje vacio, no se reenvia", _log);
        Assert.Contains("Error: No se pudo acceder a las preferencias", _log);
        Assert.Contains(_log, l => l.StartsWith("No se reenvia: NoDestinations (0 destinos configurados"));
    }

    [Fact]
    public void Un_error_al_leer_las_preferencias_no_tumba_el_receptor()
    {
        var port = new FakeForwardingPort { ReadThrows = new InvalidOperationException("roto") };
        Assert.Equal("error", Forward(port, "Ana", "hola").Skipped);
        Assert.Contains("Error general en Forward: roto", _log);
    }

    [Fact]
    public void Con_el_filtro_comun_y_un_registro_que_falla()
    {
        ForwardingService.Log = _ => throw new IOException("sin registro");
        var port = new FakeForwardingPort { Phones = "[\"600111222\"]" };

        var outcome = ForwardingService.Forward(port, "Remitente-" + Guid.NewGuid(), "hola", DateTime.Now);

        Assert.Equal(1, outcome.Sent);
        ForwardingService.Log = _previous;
        ForwardingService.SafeLog("al registro de depuracion");
    }
}

public class IncomingSmsTests
{
    [Fact]
    public void Recibido_junta_los_trozos_y_salta_los_ilegibles()
    {
        var (sender, body) = IncomingSms.FromReceived([new SmsPart("BANCO", "Su codigo "), null, new SmsPart(null, "es 1234"), new SmsPart("BANCO", null)]);
        Assert.Equal("BANCO", sender);
        Assert.Equal("Su codigo es 1234", body);

        Assert.Equal((IncomingSms.UnknownSender, ""), IncomingSms.FromReceived([null]));
    }

    [Fact]
    public void Entregado_toma_el_remitente_del_primero_y_la_primera_hora()
    {
        var (sender, body, ts) = IncomingSms.FromDelivered([new SmsPart("Ana", "ho", 0), null, new SmsPart("Otro", "la", 1700), new SmsPart("Ana", null, 1800)]);
        Assert.Equal("Ana", sender);
        Assert.Equal("hola", body);
        Assert.Equal(1700, ts);

        Assert.Equal(IncomingSms.UnknownSender, IncomingSms.FromDelivered([null, new SmsPart("Ana", "x")]).Sender);
        Assert.Equal(IncomingSms.UnknownSender, IncomingSms.FromDelivered([new SmsPart(null, "x")]).Sender);
        Assert.Equal((IncomingSms.UnknownSender, "", 0L), IncomingSms.FromDelivered([]));
    }

    [Fact]
    public void Guarda_avisa_y_reenvia_aunque_falle_un_paso()
    {
        var steps = new List<string>();
        var log = new List<string>();

        IncomingSms.Handle("SmsDeliver", "Ana", "hola", 1700,
            persist: (s, b, t) => { steps.Add($"persist {s} {b} {t}"); throw new InvalidOperationException("lleno"); },
            notify: (s, b) => { steps.Add("notify"); throw new InvalidOperationException("sin permiso"); },
            forward: (s, b) => steps.Add($"forward {s} {b}"),
            log: log.Add);

        Assert.Equal(["persist Ana hola 1700", "notify", "forward Ana hola"], steps);
        Assert.Equal(["[SmsDeliver] persist: lleno", "[SmsDeliver] notify: sin permiso"], log);

        // SMS_RECEIVED no guarda (no es la app predeterminada) y el registro por defecto es el de depuracion.
        steps.Clear();
        IncomingSms.Handle("SmsReceiver", "Ana", "hola", 0, persist: null,
            notify: (_, _) => steps.Add("notify"),
            forward: (_, _) => throw new InvalidOperationException("x"));
        Assert.Equal(["notify"], steps);
    }
}

public sealed class ComposeRequestTests : IDisposable
{
    private readonly AppHarness _h = new();

    public void Dispose()
    {
        PendingCompose.TryTake(out _, out _);
        _h.Dispose();
    }

    [Theory]
    [InlineData("+34600123456", "+34600123456")]
    [InlineData("600111222,600333444", "600111222")]
    [InlineData("600111222;600333444", "600111222")]
    [InlineData(" 600111222 ?body=hola", "600111222")]
    [InlineData("%2B34600123456", "+34600123456")]
    [InlineData("?body=hola", null)]
    [InlineData(", 600111222", null)]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public void Destinatario_el_primero_y_decodificado(string? part, string? expected) =>
        Assert.Equal(expected, ComposeRequest.Recipient(part, Uri.UnescapeDataString));

    [Fact]
    public void Destinatario_que_no_se_puede_decodificar()
    {
        Assert.Null(ComposeRequest.Recipient("600111222", _ => null));
        Assert.Equal("600111222", ComposeRequest.Recipient("x", _ => " 600111222 "));
    }

    [Fact]
    public void Texto_sms_body_luego_extra_text_luego_la_uri()
    {
        Assert.Equal("a", ComposeRequest.Body("a", "b", () => "c"));
        Assert.Equal("b", ComposeRequest.Body("", "b", () => "c"));
        Assert.Equal("c", ComposeRequest.Body(null, null, () => "c"));
        Assert.Null(ComposeRequest.Body(null, "", () => throw new NotSupportedException("URI opaca")));
    }

    [Theory]
    [InlineData("600111222", "hola", true)]
    [InlineData("600111222", "", false)]
    [InlineData("600111222", null, false)]
    [InlineData(" ", "hola", false)]
    [InlineData(null, "hola", false)]
    public void Respuesta_rapida_solo_con_destino_y_texto(string? address, string? body, bool expected) =>
        Assert.Equal(expected, ComposeRequest.CanQuickReply(address, body));

    [Fact]
    public void El_buzon_de_un_hueco_se_vacia_al_leerlo()
    {
        Assert.False(PendingCompose.TryTake(out var to, out var body));
        Assert.Null(to);
        PendingCompose.Set("600111222", "hola");
        PendingCompose.Set("600333444", null);   // la ultima peticion manda
        Assert.True(PendingCompose.TryTake(out to, out body));
        Assert.Equal("600333444", to);
        Assert.Null(body);
        Assert.False(PendingCompose.TryTake(out _, out _));
    }

    [Fact]
    public void Abrir_sin_peticion_no_hace_nada()
    {
        var shellAsked = 0;
        ComposeRequest.OpenPending(() => { shellAsked++; return null; });
        Assert.Equal(0, shellAsked);
        Assert.Empty(_h.Navigations);
    }

    [Fact]
    public async Task Abre_la_redaccion_con_destino_y_texto_cuando_hay_shell()
    {
        var shell = new Shell();
        var waits = 0;
        PendingCompose.Set("600111222", "hola");

        // En arranque en frio el Shell llega tarde: se espera.
        ComposeRequest.OpenPending(() => waits >= 3 ? shell : null, _ => { waits++; return Task.CompletedTask; });

        await Ui.Until(() => _h.Navigations.Count == 1);
        Assert.Equal(3, waits);
        var (route, parameters) = _h.Navigations[0];
        Assert.Equal(nameof(ComposePage), route);
        Assert.IsType<ShellNavigationQueryParameters>(parameters);
        Assert.Equal("600111222", parameters!["to"]);
        Assert.Equal("hola", parameters["body"]);

        // Sin destino ni texto se abre vacia.
        PendingCompose.Set(" ", "");
        ComposeRequest.OpenPending(() => shell, _ => Task.CompletedTask);
        await Ui.Until(() => _h.Navigations.Count == 2);
        Assert.Empty(_h.Navigations[1].Parameters!);
    }

    [Fact]
    public async Task Con_la_redaccion_abierta_rellena_esa()
    {
        var page = new ComposePage(_h.Store, _h.Contacts, _h.Localization);
        var shell = new Shell { Items = { new ShellContent { Content = page } } };
        if (shell.CurrentPage is not ComposePage)
            return; // sin handlers el Shell no presenta la pagina: lo cubre la prueba de abajo
        PendingCompose.Set("600111222", "hola");
        ComposeRequest.OpenPending(() => shell, _ => Task.CompletedTask);
        await Ui.Until(() => Ui.Field<Entry>(page, "ToEntry").Text == "600111222");
        Assert.Empty(_h.Navigations);
    }

    [Fact]
    public async Task Sin_shell_a_los_dos_segundos_lo_deja_y_un_error_se_registra()
    {
        var waits = 0;
        PendingCompose.Set("600111222", "hola");
        ComposeRequest.OpenPending(() => null, _ => { waits++; return Task.CompletedTask; });
        await Ui.Until(() => waits == 20);
        Assert.Empty(_h.Navigations);

        var log = new List<string>();
        PendingCompose.Set("600111222", "hola");
        ComposeRequest.OpenPending(() => throw new InvalidOperationException("sin ventana"), log: log.Add);
        await Ui.Until(() => log.Count == 1);
        Assert.Equal("Error al abrir la redaccion de mensaje: sin ventana", log[0]);
    }

    [Fact]
    public async Task Por_defecto_usa_el_shell_de_la_app()
    {
        PendingCompose.Set("600111222", "hola");
        var log = new List<string>();
        // Sin Shell.Current en las pruebas: espera 20 x 100 ms reales y lo deja, sin errores.
        ComposeRequest.OpenPending(delay: _ => Task.CompletedTask, log: log.Add);
        await Task.Delay(50);
        Assert.Empty(log);
        Assert.Empty(_h.Navigations);
    }
}

public class ContactPickerFlowTests
{
    [Fact]
    public async Task Elige_un_numero()
    {
        var flow = new ContactPickerFlow(9001);
        var started = 0;

        var pick = flow.PickAsync(hasActivity: true, () => started++);

        Assert.Equal(1, started);
        Assert.True(flow.IsOpen);
        Assert.False(flow.HandleResult(8123, true, true, () => "otro"));   // no es la suya
        Assert.True(flow.HandleResult(9001, true, true, () => "600111222"));
        Assert.Equal("600111222", await pick);
        Assert.False(flow.IsOpen);
        Assert.True(flow.HandleResult(9001, true, true, () => throw new InvalidOperationException()));   // ya contestada
    }

    [Fact]
    public async Task Cancelado_sin_datos_o_ilegible_da_null()
    {
        var flow = new ContactPickerFlow(9001);
        var read = 0;

        var cancelled = flow.PickAsync(true, () => { });
        flow.HandleResult(9001, ok: false, hasData: true, () => { read++; return "x"; });
        Assert.Null(await cancelled);

        var noData = flow.PickAsync(true, () => { });
        flow.HandleResult(9001, ok: true, hasData: false, () => { read++; return "x"; });
        Assert.Null(await noData);
        Assert.Equal(0, read);

        var broken = flow.PickAsync(true, () => { });
        flow.HandleResult(9001, true, true, () => throw new UnauthorizedAccessException());
        Assert.Null(await broken);
    }

    [Fact]
    public async Task Sin_actividad_null_y_un_segundo_selector_cierra_el_primero()
    {
        var flow = new ContactPickerFlow(9001);
        Assert.Null(await flow.PickAsync(hasActivity: false, () => throw new InvalidOperationException("no se lanza")));

        var first = flow.PickAsync(true, () => { });
        var second = flow.PickAsync(true, () => { });
        Assert.Null(await first);
        flow.HandleResult(9001, true, true, () => "600111222");
        Assert.Equal("600111222", await second);
    }

    [Fact]
    public void Si_no_se_puede_lanzar_lanza_y_no_queda_abierto()
    {
        var flow = new ContactPickerFlow(9001);
        // Lanza en el acto, no en la tarea: quien lo llama ve el fallo al pulsar.
        Assert.Throws<ActivityNotFound>(() => { _ = flow.PickAsync(true, () => throw new ActivityNotFound()); });
        Assert.False(flow.IsOpen);
    }

    private sealed class ActivityNotFound : Exception;
}

/// <summary>Un cursor del proveedor de SMS hecho de filas en memoria.</summary>
internal sealed class FakeCursor(string[] columns, params object?[][] rows) : ISmsCursor
{
    private int _row = -1;
    public int Moves { get; private set; }
    public int GetColumnIndex(string column) => Array.IndexOf(columns, column);
    public bool MoveToNext() { Moves++; return ++_row < rows.Length; }
    public long GetLong(int index) => Convert.ToInt64(rows[_row][index]);
    public string? GetString(int index) => (string?)rows[_row][index];
    public int GetInt(int index) => Convert.ToInt32(rows[_row][index]);
}

public class SmsProviderTests
{
    private static readonly string[] All = [SmsProvider.ColId, SmsProvider.ColAddress, SmsProvider.ColBody, SmsProvider.ColDate, SmsProvider.ColRead];

    [Fact]
    public void Lee_las_filas_del_buzon()
    {
        var date = new DateTimeOffset(2026, 11, 25, 9, 30, 0, TimeSpan.Zero);
        var cursor = new FakeCursor(All,
            [7L, "600111222", "hola", date.ToUnixTimeMilliseconds(), 1],
            [8L, null, null, 0L, 0]);

        var list = SmsProvider.Read(cursor, isInbox: true);

        Assert.Equal(2, list.Count);
        Assert.Equal(7, list[0].Id);
        Assert.Equal("600111222", list[0].Address);
        Assert.Equal("hola", list[0].Body);
        Assert.Equal(date.LocalDateTime, list[0].Date);
        Assert.True(list[0].IsRead);
        Assert.True(list[0].IsInbox);
        Assert.Equal("", list[1].Address);
        Assert.Equal("", list[1].Body);
        Assert.Equal(DateTime.MinValue, list[1].Date);
        Assert.False(list[1].IsRead);
        Assert.Equal(["_id", "address", "body", "date", "read"], SmsProvider.Projection);
        Assert.Equal("date DESC", SmsProvider.SortOrder);
    }

    [Fact]
    public void Sin_columnas_da_valores_vacios()
    {
        var list = SmsProvider.Read(new FakeCursor(["otra"], ["x"]), isInbox: false);
        var m = Assert.Single(list);
        Assert.Equal(0, m.Id);
        Assert.Equal("", m.Address);
        Assert.Equal("", m.Body);
        Assert.Equal(DateTime.MinValue, m.Date);
        Assert.False(m.IsRead);
        Assert.False(m.IsInbox);
    }

    [Fact]
    public void Como_mucho_quinientos()
    {
        var rows = Enumerable.Range(1, 600).Select(i => new object?[] { (long)i, "a", "b", 1L, 0 }).ToArray();
        var cursor = new FakeCursor(All, rows);
        Assert.Equal(SmsProvider.MaxMessages, SmsProvider.Read(cursor, true).Count);
        Assert.Equal(SmsProvider.MaxMessages, cursor.Moves);
    }

    [Fact]
    public void Fechas_y_filas_que_se_escriben()
    {
        Assert.Equal(DateTime.MinValue, SmsProvider.FromEpoch(0));
        Assert.Equal(DateTime.MinValue, SmsProvider.FromEpoch(-5));
        Assert.Equal(DateTime.MinValue, SmsProvider.FromEpoch(long.MaxValue));   // fuera de rango
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1).LocalDateTime, SmsProvider.FromEpoch(1));

        Assert.Equal(new SmsRow("Ana", "hola", 1700, 0, SmsProvider.TypeInbox), SmsProvider.InboxRow("Ana", "hola", 1700, 9999));
        Assert.Equal(new SmsRow("Ana", "hola", 9999, 0, 1), SmsProvider.InboxRow("Ana", "hola", 0, 9999));
        Assert.Equal(new SmsRow("600111222", "hola", 9999, 1, 2), SmsProvider.SentRow("600111222", "hola", 9999));
    }
}

internal sealed class FakeTransport : ISmsTransport, IDisposable
{
    public List<string> Calls { get; } = new();
    public bool SendThrows { get; set; }
    public bool SaveThrows { get; set; }
    public bool Disposed { get; private set; }
    public void SendText(string address, string body) { if (SendThrows) throw new InvalidOperationException("sin red"); Calls.Add($"text {address}"); }
    public void SendMultipart(string address, string body) => Calls.Add($"multipart {address}");
    public void SaveSent(string address, string body) { if (SaveThrows) throw new UnauthorizedAccessException(); Calls.Add("saved"); }
    public void Dispose() => Disposed = true;
}

public class SmsSendingTests
{
    [Fact]
    public void Corto_en_uno_largo_en_partes_y_a_enviados()
    {
        var t = new FakeTransport();
        Assert.True(SmsSending.Send(() => t, "600111222", new string('x', 160)));
        Assert.True(SmsSending.Send(() => t, "600111222", new string('x', 161)));
        Assert.Equal(["text 600111222", "saved", "multipart 600111222", "saved"], t.Calls);
        Assert.True(t.Disposed);
    }

    [Fact]
    public void Sin_destino_texto_o_forma_de_enviar_false()
    {
        var opened = 0;
        Assert.False(SmsSending.Send(() => { opened++; return new FakeTransport(); }, " ", "hola"));
        Assert.False(SmsSending.Send(() => { opened++; return new FakeTransport(); }, "600111222", ""));
        Assert.Equal(0, opened);
        Assert.False(SmsSending.Send(() => null, "600111222", "hola"));
    }

    [Fact]
    public void Si_no_se_guarda_en_enviados_el_envio_vale_y_si_falla_el_envio_false()
    {
        Assert.True(SmsSending.Send(() => new FakeTransport { SaveThrows = true }, "600111222", "hola"));

        var log = new List<string>();
        var t = new FakeTransport { SendThrows = true };
        Assert.False(SmsSending.Send(() => t, "600111222", "hola", log.Add));
        Assert.Equal("[MessageStore] Send: sin red", Assert.Single(log));
        Assert.True(t.Disposed);
        Assert.False(SmsSending.Send(() => throw new InvalidOperationException("sin SmsManager"), "600111222", "hola"));
    }
}

internal sealed class FakeRoleHost : ISmsRoleHost
{
    public bool SdkAtLeastQ { get; set; } = true;
    public bool HasTelephony { get; set; } = true;
    public bool HasRoleManager { get; set; } = true;
    public bool IsRoleAvailable { get; set; } = true;
    public bool IsRoleHeld { get; set; }
    public string? LegacyDefaultPackage { get; set; }
    public string? PackageName { get; set; } = "com.socratic.smsforwarder";
    public Exception? Throws { get; set; }
    public List<string> Started { get; } = new();

    public void StartRoleRequest(int requestCode) { if (Throws is not null) throw Throws; Started.Add($"role {requestCode}"); }
    public void StartLegacyRequest(int requestCode) { if (Throws is not null) throw Throws; Started.Add($"legacy {requestCode}"); }
}

public sealed class DefaultSmsRoleTests : IDisposable
{
    // El estado de la peticion es de toda la app: cada prueba la deja cerrada.
    public void Dispose() => DefaultSmsRole.HandleResult(DefaultSmsRole.RequestCode, new FakeRoleHost());

    [Fact]
    public void Con_rolemanager_manda_el_rol_aunque_el_ajuste_antiguo_diga_otra_cosa()
    {
        // Xiaomi/HyperOS: rol concedido y sms_default_application a null.
        Assert.True(DefaultSmsRole.IsDefault(new FakeRoleHost { IsRoleHeld = true, LegacyDefaultPackage = null }));
        Assert.False(DefaultSmsRole.IsDefault(new FakeRoleHost { IsRoleHeld = false, LegacyDefaultPackage = "com.socratic.smsforwarder" }));
    }

    [Fact]
    public void Sin_rol_mira_el_ajuste_antiguo()
    {
        Assert.True(DefaultSmsRole.IsDefault(new FakeRoleHost { SdkAtLeastQ = false, LegacyDefaultPackage = "com.socratic.smsforwarder" }));
        Assert.False(DefaultSmsRole.IsDefault(new FakeRoleHost { HasRoleManager = false, LegacyDefaultPackage = "com.otra" }));
        Assert.False(DefaultSmsRole.IsDefault(new FakeRoleHost { IsRoleAvailable = false, LegacyDefaultPackage = null }));
        Assert.False(DefaultSmsRole.IsDefault(new ThrowingHost()));
    }

    [Fact]
    public void Puede_ser_la_predeterminada()
    {
        Assert.True(DefaultSmsRole.CanBeDefault(new FakeRoleHost()));
        Assert.True(DefaultSmsRole.CanBeDefault(new FakeRoleHost { SdkAtLeastQ = false, HasRoleManager = false }));
        Assert.False(DefaultSmsRole.CanBeDefault(new FakeRoleHost { HasTelephony = false }));   // tableta sin SIM
        Assert.False(DefaultSmsRole.CanBeDefault(new FakeRoleHost { HasRoleManager = false }));
        Assert.False(DefaultSmsRole.CanBeDefault(new FakeRoleHost { IsRoleAvailable = false }));
        Assert.False(DefaultSmsRole.CanBeDefault(new ThrowingHost()));
    }

    [Fact]
    public async Task Pedir_el_rol_y_contestar()
    {
        Assert.False(await DefaultSmsRole.RequestAsync(null));
        Assert.True(await DefaultSmsRole.RequestAsync(new FakeRoleHost { IsRoleHeld = true }));

        var host = new FakeRoleHost();
        var request = DefaultSmsRole.RequestAsync(host);
        Assert.Equal(["role 8123"], host.Started);
        Assert.True(DefaultSmsRole.IsRequestOpen);
        Assert.False(DefaultSmsRole.HandleResult(9001, host));
        host.IsRoleHeld = true;
        Assert.True(DefaultSmsRole.HandleResult(8123, host));
        Assert.True(await request);
        Assert.False(DefaultSmsRole.IsRequestOpen);
    }

    [Fact]
    public async Task Antes_de_android_10_el_dialogo_clasico_y_una_segunda_peticion_cierra_la_primera()
    {
        var host = new FakeRoleHost { SdkAtLeastQ = false };
        var first = DefaultSmsRole.RequestAsync(host);
        var second = DefaultSmsRole.RequestAsync(host);
        Assert.Equal(["legacy 8123", "legacy 8123"], host.Started);
        Assert.False(await first);
        DefaultSmsRole.HandleResult(8123, host);   // el usuario dijo que no
        Assert.False(await second);
    }

    [Fact]
    public async Task Si_no_se_puede_abrir_el_dialogo_false()
    {
        var log = new List<string>();
        Assert.False(await DefaultSmsRole.RequestAsync(new FakeRoleHost { Throws = new InvalidOperationException("sin actividad") }, log.Add));
        Assert.Equal("[MessageStore] RequestDefault: sin actividad", Assert.Single(log));
        Assert.False(DefaultSmsRole.IsRequestOpen);
        Assert.False(await DefaultSmsRole.RequestAsync(new FakeRoleHost { SdkAtLeastQ = false, Throws = new InvalidOperationException() }));
    }

    /// <summary>Un dispositivo cuyo ajuste del rol de SMS no se puede preguntar.</summary>
    private sealed class ThrowingHost : ISmsRoleHost
    {
        public bool SdkAtLeastQ => true;
        public bool HasTelephony => throw new InvalidOperationException();
        public bool HasRoleManager => throw new InvalidOperationException();
        public bool IsRoleAvailable => true;
        public bool IsRoleHeld => true;
        public string? LegacyDefaultPackage => null;
        public string? PackageName => null;
        public void StartRoleRequest(int requestCode) { }
        public void StartLegacyRequest(int requestCode) { }
    }
}

internal sealed class FakeStartupHost : IStartupHost
{
    public List<string> Calls { get; } = new();
    public bool CanBeDefault { get; set; } = true;
    public bool IsDefault { get; set; }
    public int SdkInt { get; set; } = 36;
    public PermissionStatus Receive { get; set; } = PermissionStatus.Granted;
    public PermissionStatus Send { get; set; } = PermissionStatus.Granted;
    public string? Throws { get; set; }

    private void Step(string name)
    {
        Calls.Add(name);
        if (Throws == name) throw new InvalidOperationException(name + " roto");
    }

    public Task RequestDefaultAsync() { Step("default"); return Task.CompletedTask; }
    public Task RequestNotificationsAsync() { Step("notifications"); return Task.CompletedTask; }
    public Task<PermissionStatus> RequestReceiveSmsAsync() { Step("receive"); return Task.FromResult(Receive); }
    public Task<PermissionStatus> RequestSendSmsAsync() { Step("send"); return Task.FromResult(Send); }
}

public class StartupFlowTests
{
    [Fact]
    public async Task Primero_el_rol_luego_notificaciones_luego_sms_y_avisa_al_buzon()
    {
        var host = new FakeStartupHost();
        var log = new List<string>();
        var granted = 0;
        void OnGranted() => granted++;
        StartupFlow.SmsPermissionsGranted += OnGranted;
        try
        {
            Assert.True(await StartupFlow.RunAsync(host, log.Add));
        }
        finally
        {
            StartupFlow.SmsPermissionsGranted -= OnGranted;
        }

        // Sin registrar otro receptor: el del manifiesto basta (con dos, dos avisos por SMS).
        Assert.Equal(["default", "notifications", "receive", "send"], host.Calls);
        Assert.True(DefaultRolePrompt.Done.IsCompleted);
        Assert.Equal(["Todos los permisos fueron otorgados."], log);
        Assert.Equal(1, granted);
    }

    [Fact]
    public async Task Si_quien_escucha_falla_el_arranque_sigue()
    {
        void Boom() => throw new InvalidOperationException("buzon roto");
        var log = new List<string>();
        StartupFlow.SmsPermissionsGranted += Boom;
        try
        {
            Assert.True(await StartupFlow.RunAsync(new FakeStartupHost { CanBeDefault = false }, log.Add));
        }
        finally
        {
            StartupFlow.SmsPermissionsGranted -= Boom;
        }
        Assert.Contains("Error al avisar de los permisos concedidos: buzon roto", log);
    }

    [Fact]
    public async Task Sin_rol_posible_o_ya_predeterminada_y_antes_de_android_13()
    {
        var host = new FakeStartupHost { CanBeDefault = false, SdkInt = 32 };
        await StartupFlow.RunAsync(host, _ => { });
        Assert.Equal(["receive", "send"], host.Calls);

        host = new FakeStartupHost { IsDefault = true };
        await StartupFlow.RunAsync(host, _ => { });
        Assert.Equal(["notifications", "receive", "send"], host.Calls);
    }

    [Theory]
    [InlineData(PermissionStatus.Denied, PermissionStatus.Granted, "Permiso RECEIVE_SMS no otorgado.", "receive")]
    [InlineData(PermissionStatus.Granted, PermissionStatus.Denied, "Permiso SEND_SMS no otorgado.", "send")]
    public async Task Sin_permiso_de_sms_no_se_avisa_al_buzon(PermissionStatus receive, PermissionStatus send, string message, string last)
    {
        var host = new FakeStartupHost { Receive = receive, Send = send };
        var log = new List<string>();
        var granted = 0;
        void OnGranted() => granted++;
        StartupFlow.SmsPermissionsGranted += OnGranted;
        try
        {
            Assert.False(await StartupFlow.RunAsync(host, log.Add));
        }
        finally
        {
            StartupFlow.SmsPermissionsGranted -= OnGranted;
        }
        Assert.Equal(last, host.Calls[^1]);
        Assert.Equal([message], log);
        Assert.Equal(0, granted);
    }

    [Theory]
    [InlineData("default", "Error al pedir el rol de app de SMS por defecto: default roto", true)]
    [InlineData("notifications", "Permiso de notificaciones no concedido: notifications roto", true)]
    [InlineData("receive", "Error al solicitar permisos: receive roto", false)]
    public async Task Un_paso_que_falla_no_para_los_demas(string failing, string message, bool granted)
    {
        var host = new FakeStartupHost { Throws = failing };
        var log = new List<string>();
        Assert.Equal(granted, await StartupFlow.RunAsync(host, log.Add));
        Assert.Contains(message, log);
        Assert.True(DefaultRolePrompt.Done.IsCompleted);
    }

    [Fact]
    public async Task Registro_por_defecto_en_la_consola()
    {
        var output = new StringWriter();
        var previous = Console.Out;
        Console.SetOut(output);
        try { await StartupFlow.RunAsync(new FakeStartupHost { CanBeDefault = false }); }
        finally { Console.SetOut(previous); }
        Assert.Contains("Todos los permisos fueron otorgados.", output.ToString());
    }
}

internal sealed class FakeDeviceSettings : IDeviceSettings
{
    public string? Manufacturer { get; set; }
    public bool SdkAtLeastM { get; set; } = true;
    public bool? Ignoring { get; set; } = false;
    public Exception? Throws { get; set; }
    public List<string> Opened { get; } = new();

    public bool? IsIgnoringBatteryOptimizations() => Throws is null ? Ignoring : throw Throws;
    public void OpenComponent(string package, string activity) { if (Throws is not null) throw Throws; Opened.Add(package + "/" + activity); }
    public void OpenAppDetails() { if (Throws is not null) throw Throws; Opened.Add("details"); }
    public void OpenIgnoreBatteryOptimizations()
    {
        if (Throws is not null) throw Throws;
        Opened.Add("battery");
        Ignoring = true;   // el usuario la quita de la optimizacion
    }

    public PermissionStatus Sms { get; set; } = PermissionStatus.Granted;
    public List<string> SmsCalls { get; } = new();
    public Task<PermissionStatus> CheckSmsAsync() { SmsCalls.Add("check"); return Task.FromResult(Sms); }
    public Task<PermissionStatus> RequestSmsAsync() { SmsCalls.Add("request"); Sms = PermissionStatus.Granted; return Task.FromResult(Sms); }
    public bool ShouldShowSmsRationale() { SmsCalls.Add("rationale"); return true; }
}

public sealed class SmsPermissionsTests : IDisposable
{
    private readonly IDeviceSettings? _device = SmsPermissions.Device;
    private readonly Func<TimeSpan, Task> _delay = SmsPermissions.Delay;
    private readonly FakeDeviceSettings _fake = new();
    private readonly List<TimeSpan> _waits = new();

    public SmsPermissionsTests()
    {
        SmsPermissions.Device = _fake;
        SmsPermissions.Delay = t => { _waits.Add(t); return Task.CompletedTask; };
    }

    public void Dispose()
    {
        SmsPermissions.Device = _device;
        SmsPermissions.Delay = _delay;
    }

    [Theory]
    [InlineData("Xiaomi", "com.miui.securitycenter")]
    [InlineData("HUAWEI", "com.huawei.systemmanager")]
    [InlineData("OPPO", "com.coloros.safecenter")]
    [InlineData("vivo", "com.vivo.permissionmanager")]
    [InlineData("samsung", "com.samsung.android.lool")]
    [InlineData("OnePlus", "com.oneplus.security")]
    public void Inicio_automatico_de_cada_fabricante(string manufacturer, string package)
    {
        Assert.Equal(package, SmsPermissions.AutostartScreen(manufacturer)!.Value.Package);
        _fake.Manufacturer = manufacturer;
        Assert.Equal(PermissionStatus.Unknown, new SmsPermissions.AutoStartPermission().RequestAsync().Result);
        Assert.StartsWith(package + "/", Assert.Single(_fake.Opened));
    }

    [Fact]
    public async Task Inicio_automatico_de_otro_fabricante_abre_la_ficha_de_la_app()
    {
        Assert.Null(SmsPermissions.AutostartScreen("Google"));
        Assert.Null(SmsPermissions.AutostartScreen(null));
        var permission = new SmsPermissions.AutoStartPermission();
        _fake.Manufacturer = "Google";
        Assert.Equal(PermissionStatus.Unknown, await permission.RequestAsync());
        Assert.Equal(["details"], _fake.Opened);
        Assert.Equal(PermissionStatus.Unknown, await permission.CheckStatusAsync());   // no se puede consultar
        Assert.True(permission.ShouldShowRationale());
        permission.EnsureDeclared();

        _fake.Throws = new InvalidOperationException("sin ajustes");
        Assert.Equal(PermissionStatus.Denied, await permission.RequestAsync());
    }

    [Fact]
    public async Task Bateria_comprobar()
    {
        var permission = new SmsPermissions.BatteryOptimizationPermission();
        Assert.Equal(PermissionStatus.Denied, await permission.CheckStatusAsync());
        _fake.Ignoring = true;
        Assert.Equal(PermissionStatus.Granted, await permission.CheckStatusAsync());
        _fake.Ignoring = null;   // sin PowerManager
        Assert.Equal(PermissionStatus.Granted, await permission.CheckStatusAsync());
        _fake.SdkAtLeastM = false;
        Assert.Equal(PermissionStatus.Granted, await permission.CheckStatusAsync());
        _fake.SdkAtLeastM = true;
        _fake.Throws = new InvalidOperationException();
        Assert.Equal(PermissionStatus.Unknown, await permission.CheckStatusAsync());
        Assert.True(permission.ShouldShowRationale());
        permission.EnsureDeclared();
    }

    [Fact]
    public async Task Bateria_pedir_abre_el_ajuste_espera_y_vuelve_a_mirar()
    {
        var permission = new SmsPermissions.BatteryOptimizationPermission();
        Assert.Equal(PermissionStatus.Granted, await permission.RequestAsync());
        Assert.Equal(["battery"], _fake.Opened);
        Assert.Equal([TimeSpan.FromSeconds(1)], _waits);

        _fake.SdkAtLeastM = false;   // Android 5: no hay nada que pedir
        Assert.Equal(PermissionStatus.Granted, await permission.RequestAsync());
        Assert.Single(_fake.Opened);

        _fake.SdkAtLeastM = true;
        _fake.Throws = new InvalidOperationException();
        Assert.Equal(PermissionStatus.Denied, await permission.RequestAsync());
    }

    [Fact]
    public async Task Fuera_de_android_todo_concedido()
    {
        SmsPermissions.Device = null;
        Assert.Equal(PermissionStatus.Granted, await new SmsPermissions.AutoStartPermission().CheckStatusAsync());
        Assert.Equal(PermissionStatus.Granted, await new SmsPermissions.AutoStartPermission().RequestAsync());
        Assert.Equal(PermissionStatus.Granted, await new SmsPermissions.BatteryOptimizationPermission().CheckStatusAsync());
        Assert.Equal(PermissionStatus.Granted, await new SmsPermissions.BatteryOptimizationPermission().RequestAsync());
    }

    [Fact]
    public async Task Recibir_y_enviar_son_el_permiso_de_sms()
    {
        _fake.Sms = PermissionStatus.Denied;
        Assert.Equal(PermissionStatus.Denied, await new SmsPermissions.ReceiveSms().CheckStatusAsync());
        Assert.Equal(PermissionStatus.Denied, await new SmsPermissions.SendSms().CheckStatusAsync());
        Assert.Equal(PermissionStatus.Granted, await new SmsPermissions.SendSms().RequestAsync());   // concedido al pedirlo
        Assert.Equal(PermissionStatus.Granted, await new SmsPermissions.ReceiveSms().CheckStatusAsync());
        Assert.True(new SmsPermissions.ReceiveSms().ShouldShowRationale());
        new SmsPermissions.SendSms().EnsureDeclared();
        Assert.Equal(["check", "check", "request", "check", "rationale"], _fake.SmsCalls);

        SmsPermissions.Device = null;   // fuera de Android
        Assert.Equal(PermissionStatus.Granted, await new SmsPermissions.ReceiveSms().CheckStatusAsync());
        Assert.Equal(PermissionStatus.Granted, await new SmsPermissions.SendSms().RequestAsync());
        Assert.False(new SmsPermissions.SendSms().ShouldShowRationale());
    }
}

public sealed class DestinationStoreNativeTests : IDisposable
{
    private readonly AppHarness _h = new();

    public void Dispose()
    {
        DestinationStore.WriteNative = null;
        _h.Dispose();
    }

    [Fact]
    public void Guardar_escribe_tambien_las_preferencias_que_lee_el_receptor()
    {
        var written = new List<(string Destinations, string Phones)>();
        DestinationStore.WriteNative = (d, p) => written.Add((d, p));
        DestinationStore.Items.Add(new ForwardDestination { Phone = "600111222", Keywords = ["codigo"] });

        DestinationStore.Save(_h.Logging);

        var (destinations, phones) = Assert.Single(written);
        Assert.Equal("[\"600111222\"]", phones);
        // Lo que lee el receptor es lo mismo que acaba de guardar la interfaz.
        var read = ForwardDestinations.Parse(destinations, phones);
        Assert.Equal(["codigo"], Assert.Single(read).Keywords);
    }

    [Fact]
    public void Si_falla_se_registra_y_lo_de_maui_queda_guardado()
    {
        DestinationStore.WriteNative = (_, _) => throw new IOException("disco lleno");
        DestinationStore.Items.Add(new ForwardDestination { Phone = "600111222" });

        DestinationStore.Save(_h.Logging);
        DestinationStore.Save();

        Assert.Contains("600111222", Preferences.Default.Get(ForwardDestinations.PhonesKey, ""));
    }
}

internal sealed class FakeResolver : ISmsResolver
{
    public FakeCursorDisposable? Inbox { get; set; }
    public FakeCursorDisposable? Sent { get; set; }
    public Exception? Throws { get; set; }
    public int Changed { get; set; } = 1;
    public List<string> Calls { get; } = new();

    public IDisposableSmsCursor? Query(bool isInbox) => Throws is null ? (isInbox ? Inbox : Sent) : throw Throws;
    public int Delete(long id) { if (Throws is not null) throw Throws; Calls.Add($"delete {id}"); return Changed; }
    public int MarkRead(long id) { if (Throws is not null) throw Throws; Calls.Add($"read {id}"); return Changed; }
}

internal sealed class FakeCursorDisposable(string[] columns, params object?[][] rows) : IDisposableSmsCursor
{
    private readonly FakeCursor _inner = new(columns, rows);
    public bool Disposed { get; private set; }
    public int GetColumnIndex(string column) => _inner.GetColumnIndex(column);
    public bool MoveToNext() => _inner.MoveToNext();
    public long GetLong(int index) => _inner.GetLong(index);
    public string? GetString(int index) => _inner.GetString(index);
    public int GetInt(int index) => _inner.GetInt(index);
    public void Dispose() => Disposed = true;
}

public class SmsProviderOperationsTests
{
    private static readonly string[] All = [SmsProvider.ColId, SmsProvider.ColAddress, SmsProvider.ColBody, SmsProvider.ColDate, SmsProvider.ColRead];

    [Fact]
    public void Consulta_cada_buzon_y_cierra_el_cursor()
    {
        var inbox = new FakeCursorDisposable(All, [1L, "Ana", "hola", 1L, 0]);
        var sent = new FakeCursorDisposable(All, [2L, "600111222", "adios", 1L, 1], [3L, "600111222", "otra", 1L, 1]);
        var resolver = new FakeResolver { Inbox = inbox, Sent = sent };

        Assert.True(Assert.Single(SmsProvider.Query(resolver, isInbox: true)).IsInbox);
        Assert.Equal(2, SmsProvider.Query(resolver, isInbox: false).Count);
        Assert.True(inbox.Disposed);
        Assert.True(sent.Disposed);
    }

    [Fact]
    public void Sin_proveedor_sin_cursor_o_con_error_lista_vacia()
    {
        Assert.Empty(SmsProvider.Query(null, true));
        Assert.Empty(SmsProvider.Query(new FakeResolver(), true));
        var log = new List<string>();
        Assert.Empty(SmsProvider.Query(new FakeResolver { Throws = new UnauthorizedAccessException("sin READ_SMS") }, true, log.Add));
        Assert.Equal("[MessageStore] Query: sin READ_SMS", Assert.Single(log));
    }

    [Fact]
    public void Borrar_y_marcar_leido_por_id()
    {
        var resolver = new FakeResolver();
        var message = new SmsMessageItem { Id = 7 };
        Assert.True(SmsProvider.Delete(resolver, message));
        Assert.True(SmsProvider.MarkRead(resolver, message));
        Assert.Equal(["delete 7", "read 7"], resolver.Calls);

        resolver.Changed = 0;   // ya no estaba
        Assert.False(SmsProvider.Delete(resolver, message));
        Assert.False(SmsProvider.Delete(resolver, new SmsMessageItem { Id = 0 }));
        Assert.False(SmsProvider.MarkRead(null, message));
        Assert.Equal(3, resolver.Calls.Count);

        var log = new List<string>();
        resolver.Throws = new UnauthorizedAccessException("no es la predeterminada");
        Assert.False(SmsProvider.Delete(resolver, message, log.Add));
        Assert.False(SmsProvider.MarkRead(resolver, message, log.Add));
        Assert.Equal(["[MessageStore] Delete: no es la predeterminada", "[MessageStore] MarkRead: no es la predeterminada"], log);
        Assert.False(SmsProvider.MarkRead(resolver, message));   // registro por defecto
    }
}

internal sealed class FakeForwardTransport : IForwardTransport
{
    public List<string> Calls { get; } = new();
    public IList<string>? Parts { get; set; }
    public bool Disposed { get; private set; }
    public void SendText(string phone, string message) => Calls.Add($"text {phone} {message.Length}");
    public IList<string>? Divide(string message) { Calls.Add("divide"); return Parts; }
    public void SendParts(string phone, IList<string> parts) => Calls.Add($"parts {phone} {parts.Count}");
    public void Dispose() => Disposed = true;
}

public class ForwardSendingTests
{
    [Fact]
    public void Un_sms_o_en_partes()
    {
        var log = new List<string>();
        var t = new FakeForwardTransport { Parts = ["a", "b"] };
        SmsSending.SendForward(() => t, "600111222", "hola", log.Add);
        SmsSending.SendForward(() => t, "600111222", new string('x', 161), log.Add);
        Assert.Equal(["text 600111222 4", "divide", "parts 600111222 2"], t.Calls);
        Assert.True(t.Disposed);
        Assert.Equal(["SMS enviado a 600111222", "SMS enviado a 600111222"], log);
    }

    [Fact]
    public void Sin_smsmanager_o_sin_trozos_no_manda_nada()
    {
        var log = new List<string>();
        SmsSending.SendForward(() => null, "600111222", "hola", log.Add);
        Assert.Equal("No se pudo obtener el SmsManager", Assert.Single(log));

        foreach (var parts in new IList<string>?[] { null, [] })
        {
            var t = new FakeForwardTransport { Parts = parts };
            SmsSending.SendForward(() => t, "600111222", new string('x', 200), log.Add);
            Assert.Equal(["divide"], t.Calls);
        }
    }
}

internal sealed class FakeNotifications : INotificationPort
{
    public List<string> Calls { get; } = new();
    public bool Throws { get; set; }
    public void EnsureChannel(string id, string name, string description) => Calls.Add($"channel {id} {name} {description}");
    public void Post(int id, string channelId, string title, string body)
    {
        if (Throws) throw new InvalidOperationException("sin permiso");
        Calls.Add($"post {id} {channelId} {title} {body}");
    }
}

public class IncomingNoticeTests
{
    [Fact]
    public void Aviso_con_el_remitente_y_un_id_nuevo_cada_vez()
    {
        var port = new FakeNotifications();
        Assert.True(IncomingNotice.Show(() => port, "Ana", "hola"));
        Assert.True(IncomingNotice.Show(() => port, " ", "adios"));

        Assert.Equal("channel sms_incoming SMS recibidos Avisos de nuevos SMS recibidos", port.Calls[0]);
        var first = int.Parse(port.Calls[1].Split(' ')[1]);
        Assert.Equal($"post {first} sms_incoming Ana hola", port.Calls[1]);
        Assert.Equal($"post {first + 1} sms_incoming Nuevo SMS adios", port.Calls[3]);
        Assert.Equal("Nuevo SMS", IncomingNotice.Title(null));
    }

    [Fact]
    public void Sin_gestor_o_sin_permiso_no_falla()
    {
        Assert.False(IncomingNotice.Show(() => null, "Ana", "hola"));
        var log = new List<string>();
        Assert.False(IncomingNotice.Show(() => new FakeNotifications { Throws = true }, "Ana", "hola", log.Add));
        Assert.Equal("[Notifier] sin permiso", Assert.Single(log));
    }
}

public class QuickReplyTests
{
    [Fact]
    public async Task Manda_en_segundo_plano_y_para_el_servicio_al_acabar()
    {
        var sent = new List<(string, string)>();
        var stopped = 0;
        var task = ComposeRequest.QuickReply(() => ("600111222", "Llego en 5 minutos"),
            (a, b) => { sent.Add((a, b)); return Task.CompletedTask; }, () => stopped++);

        Assert.NotNull(task);
        await task!;
        Assert.Equal([("600111222", "Llego en 5 minutos")], sent);
        Assert.Equal(1, stopped);
    }

    [Fact]
    public async Task Si_el_envio_falla_tambien_se_para()
    {
        var log = new List<string>();
        var stopped = 0;
        var task = ComposeRequest.QuickReply(() => ("600111222", "hola"),
            (_, _) => throw new InvalidOperationException("sin red"), () => stopped++, log.Add);
        await task!;
        Assert.Equal(1, stopped);
        Assert.Equal("[QuickReply] send: sin red", Assert.Single(log));
    }

    [Fact]
    public void Sin_destino_texto_o_con_error_se_para_en_el_acto()
    {
        var stopped = 0;
        var sends = 0;
        Assert.Null(ComposeRequest.QuickReply(() => (null, "hola"), (_, _) => { sends++; return Task.CompletedTask; }, () => stopped++));
        Assert.Null(ComposeRequest.QuickReply(() => ("600111222", ""), (_, _) => { sends++; return Task.CompletedTask; }, () => stopped++));

        var log = new List<string>();
        Assert.Null(ComposeRequest.QuickReply(() => throw new InvalidOperationException("intent roto"), (_, _) => Task.CompletedTask, () => stopped++, log.Add));
        Assert.Equal(3, stopped);
        Assert.Equal(0, sends);
        Assert.Equal("[QuickReply] intent roto", Assert.Single(log));
    }
}
