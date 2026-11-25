using SMSForwarder.Models;

namespace SMSForwarder.Services
{
    /// <summary>Lo que se lee de una fila del proveedor de SMS (el cursor de Android, o uno de mentira).</summary>
    public interface ISmsCursor
    {
        int GetColumnIndex(string column);
        bool MoveToNext();
        long GetLong(int index);
        string? GetString(int index);
        int GetInt(int index);
    }

    /// <summary>El proveedor de SMS (ContentResolver en Android): consultar un buzon y cambiar un mensaje por su id.</summary>
    public interface ISmsResolver
    {
        /// <summary>Cursor del buzon (entrada o enviados), ordenado del mas nuevo al mas viejo; null si no hay.</summary>
        IDisposableSmsCursor? Query(bool isInbox);

        /// <summary>Filas borradas.</summary>
        int Delete(long id);

        /// <summary>Filas marcadas como leidas.</summary>
        int MarkRead(long id);
    }

    /// <summary>Un cursor que hay que cerrar al acabar.</summary>
    public interface IDisposableSmsCursor : ISmsCursor, IDisposable
    {
    }

    /// <summary>Una fila que se escribe en el proveedor de SMS (buzon de entrada o enviados).</summary>
    public sealed record SmsRow(string Address, string Body, long DateMillis, int Read, int Type);

    /// <summary>
    /// El proveedor de SMS del sistema (content://sms) sin Android: nombres de columnas, como se
    /// pasa una fila a <see cref="SmsMessageItem"/> y que se escribe al guardar un mensaje.
    /// </summary>
    public static class SmsProvider
    {
        // Columnas del proveedor (nombres estables).
        public const string ColId = "_id";
        public const string ColAddress = "address";
        public const string ColBody = "body";
        public const string ColDate = "date";
        public const string ColRead = "read";
        public const string ColType = "type";

        /// <summary>Tipos de buzon (MESSAGE_TYPE_INBOX y MESSAGE_TYPE_SENT).</summary>
        public const int TypeInbox = 1;
        public const int TypeSent = 2;

        /// <summary>Tope de mensajes que se leen de cada buzon.</summary>
        public const int MaxMessages = 500;

        public static readonly string[] Projection = [ColId, ColAddress, ColBody, ColDate, ColRead];

        public const string SortOrder = ColDate + " DESC";

        /// <summary>
        /// Los mensajes del cursor, del mas nuevo al mas viejo (lo ordena la consulta), hasta
        /// <see cref="MaxMessages"/>. Una columna que falte da su valor vacio.
        /// </summary>
        public static List<SmsMessageItem> Read(ISmsCursor cursor, bool isInbox)
        {
            var list = new List<SmsMessageItem>();
            int iId = cursor.GetColumnIndex(ColId);
            int iAddr = cursor.GetColumnIndex(ColAddress);
            int iBody = cursor.GetColumnIndex(ColBody);
            int iDate = cursor.GetColumnIndex(ColDate);
            int iRead = cursor.GetColumnIndex(ColRead);

            while (list.Count < MaxMessages && cursor.MoveToNext())
            {
                long epoch = iDate >= 0 ? cursor.GetLong(iDate) : 0;
                list.Add(new SmsMessageItem
                {
                    Id = iId >= 0 ? cursor.GetLong(iId) : 0,
                    Address = iAddr >= 0 ? (cursor.GetString(iAddr) ?? "") : "",
                    Body = iBody >= 0 ? (cursor.GetString(iBody) ?? "") : "",
                    Date = FromEpoch(epoch),
                    IsRead = iRead >= 0 && cursor.GetInt(iRead) == 1,
                    IsInbox = isInbox,
                });
            }
            return list;
        }

        /// <summary>
        /// Un buzon entero: la consulta la abre <paramref name="resolver"/> (null: no hay proveedor) y
        /// un fallo da la lista vacia.
        /// </summary>
        public static List<SmsMessageItem> Query(ISmsResolver? resolver, bool isInbox, Action<string>? log = null)
        {
            if (resolver == null) return [];
            try
            {
                using var cursor = resolver.Query(isInbox);
                return cursor == null ? [] : Read(cursor, isInbox);
            }
            catch (Exception ex)
            {
                Log(log, $"[MessageStore] Query: {ex.Message}");
                return [];
            }
        }

        /// <summary>Borra el mensaje del proveedor. False si no hay proveedor, el mensaje no tiene id o no se borro.</summary>
        public static bool Delete(ISmsResolver? resolver, SmsMessageItem message, Action<string>? log = null) =>
            Change(resolver, message, r => r.Delete(message.Id), "Delete", log);

        /// <summary>Lo marca como leido en el proveedor.</summary>
        public static bool MarkRead(ISmsResolver? resolver, SmsMessageItem message, Action<string>? log = null) =>
            Change(resolver, message, r => r.MarkRead(message.Id), "MarkRead", log);

        private static bool Change(ISmsResolver? resolver, SmsMessageItem message, Func<ISmsResolver, int> change, string what, Action<string>? log)
        {
            if (resolver == null || message.Id <= 0) return false;
            try
            {
                return change(resolver) > 0;
            }
            catch (Exception ex)
            {
                Log(log, $"[MessageStore] {what}: {ex.Message}");
                return false;
            }
        }

        internal static void Log(Action<string>? log, string message) =>
            (log ?? (m => System.Diagnostics.Debug.WriteLine(m)))(message);

        /// <summary>Hora local de unos milisegundos Unix; <see cref="DateTime.MinValue"/> si no hay o no vale.</summary>
        public static DateTime FromEpoch(long millis)
        {
            if (millis <= 0) return DateTime.MinValue;
            try { return DateTimeOffset.FromUnixTimeMilliseconds(millis).LocalDateTime; }
            catch { return DateTime.MinValue; }
        }

        /// <summary>SMS entrante para el buzon (sin leer); sin hora, la de ahora.</summary>
        public static SmsRow InboxRow(string sender, string body, long timestampMillis, long nowMillis) =>
            new(sender, body, timestampMillis > 0 ? timestampMillis : nowMillis, 0, TypeInbox);

        /// <summary>SMS que se acaba de mandar, para Enviados (leido).</summary>
        public static SmsRow SentRow(string address, string body, long nowMillis) =>
            new(address, body, nowMillis, 1, TypeSent);
    }

    /// <summary>El envio de un SMS por la red (SmsManager en Android).</summary>
    public interface ISmsTransport
    {
        void SendText(string address, string body);

        /// <summary>Lo trocea y lo manda en partes.</summary>
        void SendMultipart(string address, string body);

        /// <summary>Lo guarda en Enviados (solo surte efecto siendo la app predeterminada).</summary>
        void SaveSent(string address, string body);
    }

    /// <summary>El envio de un reenvio (SmsManager con aviso de enviado en Android).</summary>
    public interface IForwardTransport : IDisposable
    {
        void SendText(string phone, string message);

        /// <summary>El mensaje troceado en SMS.</summary>
        IList<string>? Divide(string message);

        void SendParts(string phone, IList<string> parts);
    }

    public static class SmsSending
    {
        /// <summary>
        /// Manda un reenvio: en partes si no cabe en un SMS (y nada si no se puede trocear). Sin
        /// SmsManager solo se registra, como siempre. Un fallo del envio sale como excepcion para
        /// que <see cref="ForwardingService"/> lo cuente en ese numero.
        /// </summary>
        public static void SendForward(Func<IForwardTransport?> open, string phone, string message, Action<string> log)
        {
            using var transport = open();
            if (transport == null)
            {
                log("No se pudo obtener el SmsManager");
                return;
            }

            if (message.Length > ForwardingRules.SmsLength)
            {
                var parts = transport.Divide(message);
                if (parts != null && parts.Count > 0)
                    transport.SendParts(phone, parts);
            }
            else
            {
                transport.SendText(phone, message);
            }
            log($"SMS enviado a {phone}");
        }

        /// <summary>
        /// Manda <paramref name="body"/> a <paramref name="address"/>: en partes si no cabe en un SMS
        /// y luego lo guarda en Enviados (si eso falla, el envio sigue valiendo). False si falta el
        /// destino o el texto, si no hay como enviar (<paramref name="open"/> da null) o si falla.
        /// </summary>
        public static bool Send(Func<ISmsTransport?> open, string address, string body, Action<string>? log = null)
        {
            if (string.IsNullOrWhiteSpace(address) || string.IsNullOrEmpty(body)) return false;
            ISmsTransport? transport = null;
            try
            {
                transport = open();
                if (transport == null) return false;
                if (body.Length > ForwardingRules.SmsLength)
                    transport.SendMultipart(address, body);
                else
                    transport.SendText(address, body);

                try { transport.SaveSent(address, body); }
                catch { }
                return true;
            }
            catch (Exception ex)
            {
                (log ?? (m => System.Diagnostics.Debug.WriteLine(m)))($"[MessageStore] Send: {ex.Message}");
                return false;
            }
            finally
            {
                (transport as IDisposable)?.Dispose();
            }
        }
    }

    /// <summary>
    /// Lo que se pregunta al sistema sobre el rol de app de SMS predeterminada. En Android lo
    /// contestan RoleManager (Android 10+) y el ajuste antiguo; en las pruebas, un doble.
    /// </summary>
    public interface ISmsRoleHost
    {
        bool SdkAtLeastQ { get; }
        bool HasTelephony { get; }
        bool HasRoleManager { get; }
        bool IsRoleAvailable { get; }
        bool IsRoleHeld { get; }

        /// <summary>El paquete predeterminado segun el ajuste antiguo (Settings.Secure).</summary>
        string? LegacyDefaultPackage { get; }

        string? PackageName { get; }

        /// <summary>Dialogo del rol (Android 10+).</summary>
        void StartRoleRequest(int requestCode);

        /// <summary>Dialogo clasico de cambiar la app de SMS (antes de Android 10).</summary>
        void StartLegacyRequest(int requestCode);
    }

    /// <summary>
    /// El rol de app de SMS predeterminada: si se tiene, si se puede tener y pedirlo (una peticion
    /// abierta a la vez, contestada en OnActivityResult).
    /// </summary>
    public static class DefaultSmsRole
    {
        public const int RequestCode = 8123;

        private static readonly PendingRequest<bool> Pending = new();

        public static bool IsRequestOpen => Pending.IsOpen;

        /// <summary>
        /// True si esta app es el gestor de SMS por defecto del sistema.
        ///
        /// Desde Android 10 la fuente de verdad es RoleManager: hay dispositivos (Xiaomi/HyperOS,
        /// por ejemplo) que conceden el rol dejando <c>Settings.Secure.sms_default_application</c>
        /// a null, y entonces GetDefaultSmsPackage devuelve null aunque el rol si este concedido.
        /// Por eso se consulta primero el rol y solo se cae al ajuste antiguo en API menores.
        /// </summary>
        public static bool IsDefault(ISmsRoleHost host)
        {
            try
            {
                if (host.SdkAtLeastQ && host.HasRoleManager && host.IsRoleAvailable)
                    return host.IsRoleHeld;

                var def = host.LegacyDefaultPackage;
                return def != null && def == host.PackageName;
            }
            catch { return false; }
        }

        /// <summary>Si el dispositivo tiene telefonia y (en Android 10+) el rol de SMS.</summary>
        public static bool CanBeDefault(ISmsRoleHost host)
        {
            try
            {
                if (!host.HasTelephony) return false;
                if (host.SdkAtLeastQ)
                    return host.HasRoleManager && host.IsRoleAvailable;
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// Pide el rol. Sin actividad (null), false; si ya se tiene, true en el acto; si no, la
        /// respuesta llega con <see cref="HandleResult"/>.
        /// </summary>
        public static Task<bool> RequestAsync(ISmsRoleHost? activity, Action<string>? log = null)
        {
            if (activity == null) return Task.FromResult(false);

            if (IsDefault(activity)) return Task.FromResult(true);

            var task = Pending.Begin(false);
            try
            {
                if (activity.SdkAtLeastQ && activity.HasRoleManager && activity.IsRoleAvailable)
                {
                    if (activity.IsRoleHeld)
                    {
                        Pending.Clear();
                        return Task.FromResult(true);
                    }
                    activity.StartRoleRequest(RequestCode);
                    return task;
                }

                // Ruta clasica (< Android 10).
                activity.StartLegacyRequest(RequestCode);
                return task;
            }
            catch (Exception ex)
            {
                (log ?? (m => System.Diagnostics.Debug.WriteLine(m)))($"[MessageStore] RequestDefault: {ex.Message}");
                Pending.Clear();
                return Task.FromResult(false);
            }
        }

        /// <summary>Respuesta de una actividad. True si era la del rol.</summary>
        public static bool HandleResult(int requestCode, ISmsRoleHost host)
        {
            if (requestCode != RequestCode) return false;
            Pending.Complete(IsDefault(host));
            return true;
        }
    }
}
