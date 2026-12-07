namespace SMSForwarder.Services
{
    /// <summary>Un trozo de SMS ya leido del PDU: remitente, texto y hora (milisegundos Unix, 0 si no la hay).</summary>
    public readonly record struct SmsPart(string? Address, string? Body, long TimestampMillis = 0);

    /// <summary>
    /// Lo que hacen los receptores de Android con un SMS entrante, sin Android: juntar los trozos de
    /// un mensaje multiparte y, con el mensaje entero, guardarlo, avisar y reenviarlo. Cada paso va
    /// por separado: si uno falla, los demas siguen.
    /// </summary>
    public static class IncomingSms
    {
        public const string UnknownSender = "Desconocido";

        /// <summary>
        /// SMS_RECEIVED: el texto es la suma de los trozos y el remitente el del ultimo trozo que lo
        /// trae (null: un PDU que no se pudo leer, se salta).
        /// </summary>
        public static (string Sender, string Body) FromReceived(IEnumerable<SmsPart?> parts)
        {
            var sender = UnknownSender;
            var body = new System.Text.StringBuilder();
            foreach (var part in parts)
            {
                if (part is not { } p) continue;
                sender = p.Address ?? sender;
                body.Append(p.Body ?? "");
            }
            return (sender, body.ToString());
        }

        /// <summary>
        /// SMS_DELIVER: el remitente es el del primer trozo y la hora, la primera que no sea 0.
        /// </summary>
        public static (string Sender, string Body, long TimestampMillis) FromDelivered(IReadOnlyList<SmsPart?> parts)
        {
            var sender = parts.Count > 0 ? parts[0]?.Address ?? UnknownSender : UnknownSender;
            var body = new System.Text.StringBuilder();
            long ts = 0;
            foreach (var part in parts)
            {
                if (part is not { } p) continue;
                body.Append(p.Body ?? "");
                if (ts == 0) ts = p.TimestampMillis;
            }
            return (sender, body.ToString(), ts);
        }

        /// <summary>
        /// El mismo SMS_RECEIVED visto dos veces (dos receptores, broadcast repetido): el segundo ni
        /// avisa ni reenvia. Antes el filtro solo estaba en el reenvio y salian dos avisos iguales.
        /// </summary>
        private static readonly DuplicateFilter Received = new(TimeSpan.FromSeconds(5));

        /// <summary>
        /// SMS_RECEIVED entero: si la app es la predeterminada no hace nada (SMS_DELIVER se encarga y
        /// asi no se reenvia dos veces); si no, lee los trozos (null: el broadcast no traia PDU),
        /// descarta el repetido, avisa y reenvia. Nada de lo que falle sale del receptor.
        /// </summary>
        public static void OnReceived(Func<bool> isDefaultApp, Func<IReadOnlyList<SmsPart?>?> readParts,
            Action<string, string> notify, Action<string, string> forward, Action<string>? log = null,
            DuplicateFilter? duplicates = null, Func<DateTime>? now = null)
        {
            log ??= message => System.Diagnostics.Debug.WriteLine(message);
            try
            {
                if (isDefaultApp()) return;
                var parts = readParts();
                if (parts == null || parts.Count == 0) return;
                var (sender, body) = FromReceived(parts);
                if ((duplicates ?? Received).IsDuplicate(sender, body, (now ?? (() => DateTime.UtcNow))()))
                {
                    log("[SmsReceiver] Mensaje repetido: ni aviso ni reenvio.");
                    return;
                }
                Handle("SmsReceiver", sender, body, 0, persist: null, notify, forward, log);
            }
            catch (Exception ex)
            {
                log($"[SmsReceiver] Error: {ex.Message}");
            }
        }

        /// <summary>
        /// Guarda (solo si se pasa <paramref name="persist"/>: la app predeterminada), avisa y
        /// reenvia. Un fallo en un paso se registra y no impide los siguientes.
        /// </summary>
        public static void Handle(string tag, string sender, string body, long timestampMillis,
            Action<string, string, long>? persist, Action<string, string> notify, Action<string, string> forward,
            Action<string>? log = null)
        {
            log ??= message => System.Diagnostics.Debug.WriteLine(message);
            if (persist is not null)
                Step(tag, "persist", () => persist(sender, body, timestampMillis), log);
            Step(tag, "notify", () => notify(sender, body), log);
            Step(tag, "forward", () => forward(sender, body), log);
        }

        private static void Step(string tag, string name, Action action, Action<string> log)
        {
            try { action(); }
            catch (Exception ex) { log($"[{tag}] {name}: {ex.Message}"); }
        }
    }
}
