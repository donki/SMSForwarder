namespace SMSForwarder.Services
{
    /// <summary>
    /// Peticiones de «enviar mensaje» que llegan de otras apps o del sistema (sms:, smsto:, la
    /// respuesta rapida a una llamada): sacar el destinatario y el texto del intent y abrir la
    /// redaccion. Lo que es Android (leer el intent, decodificar la URI) lo pasa la plataforma.
    /// </summary>
    public static class ComposeRequest
    {
        /// <summary>
        /// Numero de destino a partir de la parte especifica del esquema (<c>+34600123456</c> de
        /// <c>smsto:+34600123456</c>), que puede traer varios destinatarios separados por coma o
        /// punto y coma y una query con el cuerpo; se queda con el primero, decodificado.
        /// </summary>
        public static string? Recipient(string? schemeSpecificPart, Func<string, string?> decode)
        {
            var raw = schemeSpecificPart;
            if (string.IsNullOrWhiteSpace(raw)) return null;

            var queryStart = raw.IndexOf('?');
            if (queryStart >= 0) raw = raw.Substring(0, queryStart);

            var first = raw.Split(',', ';')[0].Trim();
            if (string.IsNullOrWhiteSpace(first)) return null;

            return decode(first)?.Trim();
        }

        /// <summary>
        /// Texto propuesto: el extra <c>sms_body</c> (convencion de Android), el <c>EXTRA_TEXT</c> de
        /// un ACTION_SEND o el parametro <c>body</c> de la URI (que falla en las URIs opacas: null).
        /// </summary>
        public static string? Body(string? smsBody, string? extraText, Func<string?> queryBody)
        {
            if (!string.IsNullOrEmpty(smsBody)) return smsBody;
            if (!string.IsNullOrEmpty(extraText)) return extraText;
            try
            {
                return queryBody();
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// La actividad de entrada (sms:, smsto:...): deja destinatario y texto en
        /// <see cref="PendingCompose"/>, abre la app y se cierra, falle lo que falle.
        /// </summary>
        public static void Accept(Func<string?> recipient, Func<string?> body, Action openApp, Action finish,
            Action<string>? log = null)
        {
            try
            {
                PendingCompose.Set(recipient(), body());
                openApp();
            }
            catch (Exception ex)
            {
                (log ?? (m => System.Diagnostics.Debug.WriteLine(m)))($"[ComposeSms] {ex.Message}");
            }
            finish();
        }

        /// <summary>La respuesta rapida solo manda algo si hay a quien y que.</summary>
        public static bool CanQuickReply(string? address, string? body) =>
            !string.IsNullOrWhiteSpace(address) && !string.IsNullOrEmpty(body);

        /// <summary>
        /// Respuesta rapida a una llamada (RESPOND_VIA_MESSAGE): lee destino y texto, y si los hay
        /// manda el SMS en segundo plano (sin bloquear el hilo del servicio). El servicio se para
        /// (<paramref name="stop"/>) al terminar el envio, o en el acto si no hay nada que mandar o
        /// algo falla. Devuelve la tarea del envio, o null si no se envia nada.
        /// </summary>
        public static Task? QuickReply(Func<(string? Address, string? Body)> read, Func<string, string, Task> send,
            Action stop, Action<string>? log = null)
        {
            log ??= message => System.Diagnostics.Debug.WriteLine(message);
            try
            {
                var (address, body) = read();
                if (CanQuickReply(address, body))
                {
                    return Task.Run(async () =>
                    {
                        try
                        {
                            await send(address!, body!);
                        }
                        catch (Exception ex)
                        {
                            log($"[QuickReply] send: {ex.Message}");
                        }
                        finally
                        {
                            stop();
                        }
                    });
                }
            }
            catch (Exception ex)
            {
                log($"[QuickReply] {ex.Message}");
            }

            stop();
            return null;
        }

        /// <summary>
        /// Abre la redaccion con lo que dejo <see cref="PendingCompose"/>, si habia algo. En arranque
        /// en frio el Shell tarda un instante en existir: se espera hasta 2 s. Con la redaccion ya
        /// abierta se rellena esa: apilar otra encima dejaba el Shell atascado (ni atras ni
        /// «Cancelar» salian).
        /// </summary>
        public static void OpenPending(Func<Shell?>? currentShell = null, Func<TimeSpan, Task>? delay = null,
            Action<string>? log = null)
        {
            if (!PendingCompose.TryTake(out var to, out var body)) return;
            currentShell ??= () => Shell.Current;
            delay ??= Task.Delay;
            log ??= Console.WriteLine;

            AppPlatform.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    for (var i = 0; i < 20 && currentShell() is null; i++)
                        await delay(TimeSpan.FromMilliseconds(100));
                    var shell = currentShell();
                    if (shell is null) return;

                    var parameters = new ShellNavigationQueryParameters();
                    if (!string.IsNullOrWhiteSpace(to)) parameters["to"] = to;
                    if (!string.IsNullOrEmpty(body)) parameters["body"] = body;

                    if (shell.CurrentPage is Pages.ComposePage open)
                    {
                        open.ApplyQueryAttributes(parameters);
                        return;
                    }

                    await AppPlatform.GoToAsync(nameof(Pages.ComposePage), parameters);
                }
                catch (Exception ex)
                {
                    log($"Error al abrir la redaccion de mensaje: {ex.Message}");
                }
            });
        }
    }

    /// <summary>
    /// Buzon de un solo hueco para la peticion de "redactar mensaje" que llega desde fuera
    /// (<c>ComposeSmsActivity</c>). La actividad de entrada es efimera y no puede navegar por
    /// Shell, asi que deja aqui destinatario y cuerpo y <c>MainActivity</c> los recoge cuando la UI
    /// de MAUI ya esta viva.
    /// </summary>
    public static class PendingCompose
    {
        private static string? _to;
        private static string? _body;
        private static bool _pending;

        public static void Set(string? to, string? body)
        {
            _to = to;
            _body = body;
            _pending = true;
        }

        /// <summary>Devuelve y consume la peticion pendiente. False si no habia ninguna.</summary>
        public static bool TryTake(out string? to, out string? body)
        {
            to = _to;
            body = _body;
            var had = _pending;
            _pending = false;
            _to = null;
            _body = null;
            return had;
        }
    }
}
